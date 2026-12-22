namespace Sadk.Engine.Mods;

/// <summary>
/// A setting of a mod named on its code (docs/remake/mods.md §6.2): the base of <c>[StartupSetting]</c>,
/// <c>[MatchSetting]</c> (<c>Sadk.Engine.Simulation</c>) and <see cref="UserSettingAttribute"/>. With a <see cref="Default"/> the
/// attribute <b>declares</b> the setting: the mod set declares it in the mod's settings stage, after the stages the mod added
/// itself, with the default's type, the bounds, the choices and the description written here, so a value is never typed
/// twice. Without one it only names a setting declared elsewhere (another property's attribute, a stage). On a property of a
/// slot's implementation or a system the setting's value is the property's (set when the set is collected or the world is
/// made); on a class it declares a setting no property takes (a switch, a value the mod reads in its own code).
/// <code><![CDATA[
/// [OptionsSection("vikings", Title = "!vikings", Tab = "game")]
/// [SlotImplementation(Setting = "raids")]
/// [MatchSetting("raids", Default = true, Description = "Raiders come by sea")]           // the switch, declared on the class
/// public sealed class Raids(IAttackRule below) : AttackLayer(below)
/// {
///     [MatchSetting("raidSize", Default = 6, Min = 1, Max = 20, Description = "Raiders per ship")]
///     public int RaidSize { get; set; }
/// }
/// ]]></code>
/// The settings a mod's code declares are taken in the order of the classes' full names, a class's own before its properties'
/// in their order in the source, then by <see cref="Order"/>; that is the order of the rows in the options.
/// </summary>
/// <param name="name">the setting's name: without a dot the mod's own (<c>&lt;mod id&gt;.&lt;name&gt;</c>)</param>
[ModApi(Since = "0.4")]
public abstract class ModSettingAttribute(string name) : Attribute
{
    /// <summary>
    /// The setting's name.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// The default; its type is the setting's (<c>bool</c>, <c>int</c>, <c>float</c>, <c>double</c>, <c>string</c> or an enum;
    /// on a property the property's). Null: the attribute only names a setting declared elsewhere.
    /// </summary>
    public object? Default { get; set; }

    /// <summary>
    /// The smallest valid number (NaN: none); with <see cref="Max"/> the options show a slider.
    /// </summary>
    public double Min { get; set; } = double.NaN;

    /// <summary>
    /// The largest valid number (NaN: none).
    /// </summary>
    public double Max { get; set; } = double.NaN;

    /// <summary>
    /// A text setting's only valid values (a combo box in the options; each label the text key <c>!&lt;full name&gt;.&lt;choice&gt;</c>
    /// where a table has it). An enum setting's are its names.
    /// </summary>
    public string[]? Choices { get; set; }

    /// <summary>
    /// What the setting does, in plain words (the options' label when no text table has <c>!&lt;full name&gt;</c>).
    /// </summary>
    public string Description { get; set; } = "";

    /// <summary>
    /// The id of the mod's options section the setting stands in (<see cref="OptionsSectionAttribute"/>,
    /// <see cref="ModSettings.Section"/>); null: the mod's section of its own id.
    /// </summary>
    public string? Section { get; set; }

    /// <summary>
    /// Where the setting stands among the mod's settings declared by attribute (lower first; equal ones in the order they are
    /// found).
    /// </summary>
    public int Order { get; set; }

    /// <summary>
    /// Stored and read as any, but shown in no section of the options (<see cref="ModSettings.Unlisted"/>): a value the mod's
    /// own screens keep (a dialog's last choice, a list of recent files). A slot setting declared so has no control in the match
    /// set-ups' slot column (<see cref="ModSettings.IsListed"/>): the mod's own screen sets it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool Unlisted { get; set; }

    /// <summary>
    /// The setting's scope.
    /// </summary>
    public abstract SettingScope Scope { get; }
}

/// <summary>
/// Declares a <see cref="SettingScope.User"/> setting of the mod (<see cref="ModSettingAttribute"/>): presentation and input
/// only, kept in the player's profile, read with <see cref="ModSettings.Get{T}"/>; never by simulation code.
/// <code><![CDATA[
/// [UserSetting("zoomSpeed", Default = 4, Min = 1, Max = 10, Description = "How fast the camera zooms")]
/// public static class CameraSettings { }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class UserSettingAttribute(string name) : ModSettingAttribute(name)
{
    public override SettingScope Scope => SettingScope.User;
}

/// <summary>
/// A tab of the mod's own in the options (mods.md §6.2), its id and title, after the engine's tabs and those of the mods loaded
/// before: any mod may put a section into it by its id (<see cref="OptionsSectionAttribute.Tab"/>). The same as
/// <see cref="ModSettings.Tab"/> in a stage. A mod's tabs are added before its sections.
/// <code><![CDATA[
/// [OptionsTab("vikings.sagas", Title = "!vikings.sagas")]
/// [OptionsSection("sagas", Tab = "vikings.sagas")]
/// [UserSetting("skaldVoices", Default = true, Section = "sagas", Description = "Skalds sing the sagas")]
/// public static class VikingsSettings;
/// ]]></code>
/// </summary>
/// <param name="id">the tab's id</param>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class OptionsTabAttribute(string id) : Attribute
{
    public string Id { get; } = id;

    /// <summary>
    /// A text key or a title as it is shown; null: the mod's title.
    /// </summary>
    public string? Title { get; set; }
}

/// <summary>
/// Where a mod's settings show in the options (mods.md §6.2): a section of the mod's own, its id and title, on the tab it names
/// (an engine tab: <c>display</c>, <c>graphics</c>, <c>audio</c>, <c>keys</c>, <c>game</c>; or any mod's). The settings the mod
/// declares by attribute stand in the section of its own id unless they name another (<see cref="ModSettingAttribute.Section"/>);
/// a section none names a tab of goes onto a tab of the mod's own. The same as <see cref="ModSettings.Section"/> in a stage.
/// </summary>
/// <param name="id">the section's id</param>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class OptionsSectionAttribute(string id) : Attribute
{
    public string Id { get; } = id;

    /// <summary>
    /// A text key or a title as it is shown; null: the mod's title.
    /// </summary>
    public string? Title { get; set; }

    /// <summary>
    /// The tab's id; null: a tab of the mod's own.
    /// </summary>
    public string? Tab { get; set; }
}
