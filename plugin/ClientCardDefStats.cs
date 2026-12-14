using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;

// The Collection's own numbers for an edited card (CardOverrides): the client draws a card's cost, attack and health from
// its EntityDef, not from SoloStone, so an edit that only reached the engine would show the shipped numbers there and the
// new ones in a match. This writes the edited values into the def's tag map (and puts the shipped ones back on Reset).
//
// Fail-closed by construction: the tag storage is a private field of a client type, so it is resolved by probing and
// verified on a real def before anything is written. When it cannot be resolved the feature still works — a match plays the
// edited numbers, the Collection keeps the shipped ones — and one warning says so. Nothing here patches a getter: the
// numbers are written once per card, so no hot path pays for it.
internal static class ClientCardDefStats
{
    private const int AtkTag = 47, HealthTag = 45, CostTag = 48, DurabilityTag = 187;

    private static ManualLogSource log;
    private static bool available, warned;
    private static int warnedOnce;
    private static MethodInfo getEntityDef;
    private static FieldInfo tagField;
    private static Type tagEnumType;        // the client's GAME_TAG enum, when keys are enums
    private static MethodInfo setTag;       // preferred: a member that writes a tag
    private static readonly Dictionary<string, int[]> originals = new Dictionary<string, int[]>(StringComparer.Ordinal);

    internal static bool Available => available;

    internal static void Initialize(ManualLogSource logger)
    {
        log = logger;
        Resolve();
    }

    // The loader may not be up when the plugin initializes (the save opens early), so an unanswered probe is retried the
    // first time an edit needs it. A warning is logged once, when the probe gives up.
    private static void Resolve()
    {
        if (available) return;
        try
        {
            var loaderType = GameTypes.ByName("DefLoader");
            var defType = GameTypes.ByName("EntityDef");
            if (loaderType == null || defType == null) return;
            getEntityDef = loaderType?.GetMethod("GetEntityDef", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(string) }, null);
            if (getEntityDef != null && getEntityDef.ReturnType != null)
            {
                var instance = loaderType.GetMethod("Get", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null, Type.EmptyTypes, null)?.Invoke(null, null);
                // Probe with a card this build always has: a def must come back before anything is written.
                var probe = instance == null ? null : getEntityDef.Invoke(instance, new object[] { "CS2_029" });
                if (probe != null)
                {
                    setTag = FindSetTag(probe.GetType());
                    tagField = setTag == null ? FindTagField(probe.GetType(), probe, out tagEnumType) : null;
                    available = setTag != null || tagField != null;
                }
            }
            if (available) log?.LogInfo("CARD_EDITOR collection numbers follow the edited card definitions.");
            else if (log != null && warnedOnce++ == 0)
                log.LogWarning("CARD_EDITOR collection numbers unavailable so far: no writable card definition tags (retried on the next edit).");
        }
        catch (Exception error)
        {
            if (log != null && warnedOnce++ == 0)
                log.LogWarning("CARD_EDITOR collection numbers unavailable so far: " + error.GetType().Name + ": " + error.Message);
        }
    }

    /// <summary>Writes the card's edited numbers into its definition; a null member keeps what the definition shows.</summary>
    internal static void Apply(string cardId, int? cost, int? attack, int? health)
    {
        if (!available) Resolve();
        if (!available || string.IsNullOrEmpty(cardId)) return;
        try
        {
            var def = Def(cardId);
            if (def == null) return;
            if (!originals.ContainsKey(cardId))
            {
                originals[cardId] = new[] { Read(def, CostTag), Read(def, AtkTag), Read(def, HealthTag) };
            }
            if (cost.HasValue) Write(def, CostTag, cost.Value);
            bool weapon = IsWeapon(def);
            if (attack.HasValue) Write(def, AtkTag, attack.Value);
            if (health.HasValue) Write(def, weapon ? DurabilityTag : HealthTag, health.Value);
        }
        catch (Exception error) { Warn(error); }
    }

    /// <summary>Puts the shipped numbers back for one card.</summary>
    internal static void Reset(string cardId)
    {
        if (!available) Resolve();
        if (!available || string.IsNullOrEmpty(cardId)) return;
        if (!originals.TryGetValue(cardId, out var shipped)) { try { originals[cardId] = shipped = new[] { Read(Def(cardId), CostTag), Read(Def(cardId), AtkTag), Read(Def(cardId), HealthTag) }; } catch { return; } }
        try
        {
            var def = Def(cardId);
            if (def == null) return;
            Write(def, CostTag, shipped[0]);
            Write(def, AtkTag, shipped[1]);
            Write(def, HealthTag, shipped[2]);
            if (IsWeapon(def)) Write(def, DurabilityTag, shipped[2]);
            originals.Remove(cardId);
        }
        catch (Exception error) { Warn(error); }
    }

    internal static void ResetAll()
    {
        foreach (string id in new List<string>(originals.Keys)) Reset(id);
        originals.Clear();
    }

    // ---- client access ---------------------------------------------------------------------------------------------

    private static object Def(string cardId)
    {
        try
        {
            if (getEntityDef == null) return null;
            var loaderType = getEntityDef.DeclaringType;
            var instance = loaderType.GetMethod("Get", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null, Type.EmptyTypes, null)?.Invoke(null, null);
            return instance == null ? null : getEntityDef.Invoke(instance, new object[] { cardId });
        }
        catch { return null; }
    }

    private static bool IsWeapon(object def)
    {
        try { return Read(def, 202) == 7; } catch { return false; }
    }

    private static int Read(object def, int tag)
    {
        var get = def.GetType().GetMethod("GetTag", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, new[] { typeof(int) }, null)
            ?? def.GetType().GetMethod("GetTag", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (get == null) return 0;
        var parameter = get.GetParameters()[0].ParameterType;
        object key = parameter.IsEnum ? Enum.ToObject(parameter, tag) : (object)tag;
        return Convert.ToInt32(get.Invoke(def, new[] { key }));
    }

    private static void Write(object def, int tag, int value)
    {
        if (setTag != null)
        {
            var parameters = setTag.GetParameters();
            object key = parameters[0].ParameterType.IsEnum ? Enum.ToObject(parameters[0].ParameterType, tag) : (object)tag;
            setTag.Invoke(def, new[] { key, (object)value });
            return;
        }
        if (tagField == null) return;
        var map = tagField.GetValue(def);
        if (!(map is IDictionary dictionary)) return;
        object dictionaryKey = tagEnumType == null ? (object)tag : Enum.ToObject(tagEnumType, tag);
        dictionary[dictionaryKey] = value;
    }

    private static MethodInfo FindSetTag(Type defType)
    {
        for (var type = defType; type != null; type = type.BaseType)
        {
            foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (method.Name != "SetTag") continue;
                var parameters = method.GetParameters();
                if (parameters.Length != 2) continue;
                if (!parameters[1].ParameterType.Equals(typeof(int))) continue;
                var first = parameters[0].ParameterType;
                if (first.IsEnum || first.Equals(typeof(int))) return method;
            }
        }
        return null;
    }

    // The tag map is a private field on the def or its base (CardDbExport reads m_tagLists the same way). A field only
    // counts when it really holds a dictionary that carries this def's cost tag, so a renamed or reshaped field is skipped
    // rather than written blind.
    private static FieldInfo FindTagField(Type defType, object probe, out Type keyType)
    {
        keyType = null;
        for (var type = defType; type != null; type = type.BaseType)
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!typeof(IDictionary).IsAssignableFrom(field.FieldType)) continue;
                object map;
                try { map = field.GetValue(probe); } catch { continue; }
                if (!(map is IDictionary dictionary) || dictionary.Count == 0) continue;
                foreach (object key in dictionary.Keys)
                {
                    var keyEnum = key.GetType();
                    int numeric;
                    try { numeric = Convert.ToInt32(key); } catch { continue; }
                    if (numeric != CostTag) continue;
                    keyType = keyEnum.IsEnum ? keyEnum : null;
                    return field;
                }
            }
        }
        return null;
    }

    private static void Warn(Exception error)
    {
        if (warned) return;
        warned = true;
        log?.LogWarning("CARD_EDITOR collection numbers stopped for this session: " + error.GetType().Name + ": " + error.Message);
    }
}
