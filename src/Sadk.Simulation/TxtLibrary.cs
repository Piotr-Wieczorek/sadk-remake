using Sadk.Engine.Lua;
using Sadk.Engine.Text;

namespace Core.Game;

/// <summary>
/// The original's <c>txt</c> table for match scripts (<c>nMenu::System::Initialize</c> S 005dda30 registers it; lua.md §6.1):
/// its one function, <c>txt.isValid(key)</c> (<c>LuaTxt_IsValid</c> S 005da660), whether the localisation table has the key.
/// The quest machine counts briefing pages with it, so the remake answers from the base language, map scope included
/// (<see cref="TextService.IsValid"/>): every machine gets the same count whatever language its player chose.
/// </summary>
[LuaLibrary("txt")]
public sealed class TxtLibrary : LuaLibrary
{
    readonly TextService? text;

    /// <param name="text">the run's text service; without one (a runner that has no texts) every key is invalid</param>
    public TxtLibrary(TextService? text) => this.text = text;

    [LuaFunction("isValid", Class = BindingClass.Local)]
    public LuaResult IsValid(LuaArgs a) => LuaResult.Of(text?.IsValid(a.String(0)) ?? false);
}
