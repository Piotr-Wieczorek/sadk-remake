using Core.Game.Defs;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;

namespace Core.Game.Properties;

/// <summary>
/// <c>an_*</c> (animals), <c>sp_*</c> (spawn point types) (properties-data.md §2.6) and <c>sn_*</c> (sounds, §2.9).
/// </summary>
public partial class PropertiesLibrary
{
    AnimalDef Animal(LuaArgs a) => Rec<AnimalDef>(BaseKinds.Animal, a);

    /// <summary>
    /// S 0054c5c0; <c>Properties_CreateAnimalProperty</c> S 00549b50.
    /// </summary>
    [LuaFunction("an_create", Class = BindingClass.Data)]
    public LuaResult AnCreate(LuaArgs a) => Create<AnimalDef>("an_create", BaseKinds.Animal, a, replace: true);

    /// <summary>
    /// <c>an_createNamed(name)</c>: <c>an_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("an_createNamed", Class = BindingClass.Data)]
    public LuaResult AnCreateNamed(LuaArgs a) => CreateNamed<AnimalDef>("an_createNamed", BaseKinds.Animal, a, replace: true);

    /// <summary>
    /// S 0054c570.
    /// </summary>
    [LuaFunction("an_setAvoidBuildings", Class = BindingClass.Data)]
    public LuaResult AnSetAvoidBuildings(LuaArgs a)
    {
        Animal(a).AvoidBuildings = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c6b0.
    /// </summary>
    [LuaFunction("an_setName", Class = BindingClass.Data)]
    public LuaResult AnSetName(LuaArgs a)
    {
        Animal(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c780.
    /// </summary>
    [LuaFunction("an_setGfxName", Class = BindingClass.Data)]
    public LuaResult AnSetGfxName(LuaArgs a)
    {
        Animal(a).GfxName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c850.
    /// </summary>
    [LuaFunction("an_setRange", Class = BindingClass.Data)]
    public LuaResult AnSetRange(LuaArgs a)
    {
        Animal(a).Range = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c920.
    /// </summary>
    [LuaFunction("an_setMoveDistance", Class = BindingClass.Data)]
    public LuaResult AnSetMoveDistance(LuaArgs a)
    {
        Animal(a).MoveDistance = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c970.
    /// </summary>
    [LuaFunction("an_setMovementSpeed", Class = BindingClass.Data)]
    public LuaResult AnSetMovementSpeed(LuaArgs a)
    {
        Animal(a).MovementSpeed = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c9c0 → S 00554f20: stores <c>max(value, 2.0)</c>; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("an_setIdleTimeFactor", Class = BindingClass.Data)]
    public LuaResult AnSetIdleTimeFactor(LuaArgs a)
    {
        Animal(a).IdleTimeFactor = MathF.Max(a.Float(1), 2.0f);
        return Nothing;
    }

    /// <summary>
    /// S 0054c510: <c>(animal, tribe, good)</c>, appended to the tribe's list.
    /// </summary>
    [LuaFunction("an_addStackGood", Class = BindingClass.Data)]
    public LuaResult AnAddStackGood(LuaArgs a)
    {
        var animal = Animal(a);
        animal.StackGoods.GetOrAdd(RefArg<TribeDef>(BaseKinds.Tribe, a, 1), () => new DefList<Ref<GoodDef>>())
            .Add(RefArg<GoodDef>(BaseKinds.Good, a, 2));
        return Nothing;
    }

    /// <summary>
    /// S 0054c4d0.
    /// </summary>
    [LuaFunction("an_setRespawn", Class = BindingClass.Data)]
    public LuaResult AnSetRespawn(LuaArgs a)
    {
        Animal(a).Respawn = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c8a0.
    /// </summary>
    [LuaFunction("an_setDyingTime", Class = BindingClass.Data)]
    public LuaResult AnSetDyingTime(LuaArgs a)
    {
        Animal(a).DyingTime = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054c8e0.
    /// </summary>
    [LuaFunction("an_setDisappearingTime", Class = BindingClass.Data)]
    public LuaResult AnSetDisappearingTime(LuaArgs a)
    {
        Animal(a).DisappearingTime = a.Int(1);
        return Nothing;
    }

    // ---- spawn point types ----

    SpawnPointTypeDef SpawnPoint(LuaArgs a) => Rec<SpawnPointTypeDef>(BaseKinds.SpawnPointType, a);

    /// <summary>
    /// S 0054a4d0; <c>Properties_CreateSpProperty</c> S 00549950.
    /// </summary>
    [LuaFunction("sp_create", Class = BindingClass.Data)]
    public LuaResult SpCreate(LuaArgs a) => Create<SpawnPointTypeDef>("sp_create", BaseKinds.SpawnPointType, a, replace: true);

    /// <summary>
    /// <c>sp_createNamed(name)</c>: <c>sp_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("sp_createNamed", Class = BindingClass.Data)]
    public LuaResult SpCreateNamed(LuaArgs a) => CreateNamed<SpawnPointTypeDef>("sp_createNamed", BaseKinds.SpawnPointType, a, replace: true);

    /// <summary>
    /// S 0054a5c0.
    /// </summary>
    [LuaFunction("sp_setName", Class = BindingClass.Data)]
    public LuaResult SpSetName(LuaArgs a)
    {
        SpawnPoint(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054a830: plain append. An animal id for animal points, a resource type for resource points (§2.6): kept as a
    /// raw reference that resolves to an animal where it can.
    /// </summary>
    [LuaFunction("sp_addUniqueId", Class = BindingClass.Data)]
    public LuaResult SpAddUniqueId(LuaArgs a)
    {
        var sp = SpawnPoint(a);
        int id = a.Int(1);
        sp.UniqueIds.Add(Db.Registry.TryGetByOriginalId(BaseKinds.Animal, id, out var e) ? Ref.To(e) : Ref.Raw(id, BaseKinds.Animal));
        return Nothing;
    }

    /// <summary>
    /// S 0054a8e0; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("sp_setRange", Class = BindingClass.Data)]
    public LuaResult SpSetRange(LuaArgs a)
    {
        SpawnPoint(a).Range = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054a690.
    /// </summary>
    [LuaFunction("sp_setGfxName", Class = BindingClass.Data)]
    public LuaResult SpSetGfxName(LuaArgs a)
    {
        SpawnPoint(a).GfxName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054a760.
    /// </summary>
    [LuaFunction("sp_setParticleName", Class = BindingClass.Data)]
    public LuaResult SpSetParticleName(LuaArgs a)
    {
        SpawnPoint(a).ParticleName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054a930.
    /// </summary>
    [LuaFunction("sp_setType", Class = BindingClass.Data)]
    public LuaResult SpSetType(LuaArgs a)
    {
        SpawnPoint(a).Type = (SpawnType)a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054a890; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("sp_setRate", Class = BindingClass.Data)]
    public LuaResult SpSetRate(LuaArgs a)
    {
        SpawnPoint(a).Rate = a.Int(1);
        return Nothing;
    }

    // ---- sounds ----

    SoundDef Sound(LuaArgs a) => Rec<SoundDef>(BaseKinds.Sound, a);

    /// <summary>
    /// S 00550880: an inline table; a second create of an id keeps the record (§3.1 item 2).
    /// </summary>
    [LuaFunction("sn_create", Class = BindingClass.Data)]
    public LuaResult SnCreate(LuaArgs a) => Create<SoundDef>("sn_create", BaseKinds.Sound, a, replace: false);

    /// <summary>
    /// <c>sn_createNamed(name)</c>: <c>sn_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("sn_createNamed", Class = BindingClass.Data)]
    public LuaResult SnCreateNamed(LuaArgs a) => CreateNamed<SoundDef>("sn_createNamed", BaseKinds.Sound, a, replace: false);

    /// <summary>
    /// S 00550980.
    /// </summary>
    [LuaFunction("sn_setPercussion", Class = BindingClass.Data)]
    public LuaResult SnSetPercussion(LuaArgs a)
    {
        Sound(a).Percussion = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 005509d0.
    /// </summary>
    [LuaFunction("sn_setMusicTribe", Class = BindingClass.Data)]
    public LuaResult SnSetMusicTribe(LuaArgs a)
    {
        Sound(a).MusicTribe = OptRefArg<TribeDef>(BaseKinds.Tribe, a, 1);
        return Nothing;
    }

    /// <summary>
    /// S 00550a20.
    /// </summary>
    [LuaFunction("sn_setName", Class = BindingClass.Data)]
    public LuaResult SnSetName(LuaArgs a)
    {
        Sound(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 00550af0: plain append.
    /// </summary>
    [LuaFunction("sn_addFileName", Class = BindingClass.Data)]
    public LuaResult SnAddFileName(LuaArgs a)
    {
        Sound(a).FileNames.Add(a.String(1));
        return Nothing;
    }

    /// <summary>
    /// S 00550c10 → S 00555a10: also clears <c>Is3D</c> for music (1) and GUI (2); a later <c>sn_set3DSound</c> overrides it.
    /// </summary>
    [LuaFunction("sn_setType", Class = BindingClass.Data)]
    public LuaResult SnSetType(LuaArgs a)
    {
        var s = Sound(a);
        s.Type = (SoundType)a.Int(1);
        if (s.Type is SoundType.Music or SoundType.Gui) s.Is3D = false;
        return Nothing;
    }

    /// <summary>
    /// S 00550bc0: the byte the Ghidra struct calls <c>playAtHighSpeed</c>.
    /// </summary>
    [LuaFunction("sn_setLooping", Class = BindingClass.Data)]
    public LuaResult SnSetLooping(LuaArgs a)
    {
        Sound(a).Looping = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 00550c60.
    /// </summary>
    [LuaFunction("sn_setVolume", Class = BindingClass.Data)]
    public LuaResult SnSetVolume(LuaArgs a)
    {
        Sound(a).Volume = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 00550cb0.
    /// </summary>
    [LuaFunction("sn_setPriority", Class = BindingClass.Data)]
    public LuaResult SnSetPriority(LuaArgs a)
    {
        Sound(a).Priority = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 00550d00 → S 00555a40: also stores <c>(v * 30)²</c> (single precision).
    /// </summary>
    [LuaFunction("sn_set3DMinDistance", Class = BindingClass.Data)]
    public LuaResult SnSet3DMinDistance(LuaArgs a)
    {
        var s = Sound(a);
        float v = a.Float(1);
        float scaled = v * 30f;
        s.MinDistance3D = v;
        s.MinDistance3DScaledSquared = scaled * scaled;
        return Nothing;
    }

    /// <summary>
    /// S 00550d50; never called by the shipped scripts.
    /// </summary>
    [LuaFunction("sn_set3DMaxDistance", Class = BindingClass.Data)]
    public LuaResult SnSet3DMaxDistance(LuaArgs a)
    {
        Sound(a).MaxDistance3D = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 00550df0.
    /// </summary>
    [LuaFunction("sn_set2DDistance", Class = BindingClass.Data)]
    public LuaResult SnSet2DDistance(LuaArgs a)
    {
        Sound(a).Distance2D = a.Float(1);
        return Nothing;
    }

    /// <summary>
    /// S 00550da0.
    /// </summary>
    [LuaFunction("sn_set3DSound", Class = BindingClass.Data)]
    public LuaResult SnSet3DSound(LuaArgs a)
    {
        Sound(a).Is3D = a.Bool(1);
        return Nothing;
    }
}
