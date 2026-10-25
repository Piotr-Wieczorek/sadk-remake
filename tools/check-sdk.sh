#!/usr/bin/env bash
# Checks that a game folder's mod SDK gives a mod author's editor what it should (docs/remake/mods.md §11):
#
#   tools/check-sdk.sh <game folder>
#
# Each mod below is opened with tools/SdkCheck, which loads a project the way the editor's language server does
# (Roslyn's MSBuildWorkspace: a design-time build, then the compiler with the project's generators and analyzers),
# outside the game folder, against <game folder>/sdk/Mod.props:
#   1. the SDK's example as shipped: no errors, the engine among its references (the record types are the engine's,
#      the example requires no mod);
#   2. the example with a misspelled member of the engine's TribeDef: exactly CS0117;
#   3. a client mod with a node type of its own, an overlay and a dependency on core.mainmenu: no errors (the source
#      generator ran), Godot, the presentation and core.mainmenu (Sadk.MainMenu, an engine assembly) among its references;
#   4. that node type without `partial`: exactly Godot's GD0001;
#   5. the example in the source repository (src/Sdk/example, built against the repository's projects): no errors.
# Exit 0 when all hold. Needs the .NET SDK (10 for the checker).
set -euo pipefail

repo=$(cd "$(dirname "$0")/.." && pwd)
game=$(cd "${1:?usage: check-sdk.sh <game folder>}" && pwd)
[ -f "$game/sdk/Mod.props" ] || { echo "no sdk/Mod.props in $game" >&2; exit 2; }
work=${SCRATCH:-${XDG_CACHE_HOME:-$HOME/.cache}/sadk-remake/sdk-check}
rm -rf "$work"
mkdir -p "$work"
trap 'rm -rf "$work"' EXIT

dotnet build "$repo/tools/SdkCheck/SdkCheck.csproj" -o "$work/tool" -v quiet -nologo > "$work/tool-build.log" 2>&1 \
  || { cat "$work/tool-build.log" >&2; exit 1; }
failed=0
check() {   # check <name> <project> <SdkCheck options...>
  local name=$1 project=$2
  shift 2
  echo "== $name"
  # the editor restores a project when it opens it; the workspace does not
  dotnet restore "$project" -p:CopyModToGame=false -v quiet -nologo > "$work/restore.log" 2>&1 \
    || { sed 's|^|   |' "$work/restore.log"; failed=1; return; }
  if ! dotnet "$work/tool/SdkCheck.dll" "$project" -p:CopyModToGame=false "$@" | sed "s|$work|…|g; s|^|   |"; then failed=1; fi
}

# 1, 2: the example, as a mod author copies it out of the game folder
cp -r "$game/sdk/example" "$work/tribe"
sed -i "s|<Import Project=\"../Mod.props\" />|<Import Project=\"$game/sdk/Mod.props\" />|" "$work/tribe/Example.Tribe.csproj"
check "example as shipped" "$work/tribe/Example.Tribe.csproj" --reference=Sadk.Engine \
  --doc=Sadk.Engine.Content.TribeDef,Sadk.Engine.Mods.ModContext,HarmonyLib.Harmony
cp -r "$work/tribe" "$work/tribe-typo"
sed -i 's/new TribeDef { Name = /new TribeDef { Nmae = /' "$work/tribe-typo/TribeMod.cs"
check "a misspelled member of the engine's type" "$work/tribe-typo/Example.Tribe.csproj" --expect=CS0117

# 3, 4: a client mod with its own node type
mkdir -p "$work/client"
cat > "$work/client/Check.Client.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><ModId>check.client</ModId></PropertyGroup>
  <Import Project="$game/sdk/Mod.props" />
</Project>
EOF
cat > "$work/client/mod.xml" <<'EOF'
<Mod id="check.client" version="0.1.0">
  <Dependencies><Requires id="core.mainmenu"/></Dependencies>
  <Assemblies><Client>bin/Check.Client.dll</Client></Assemblies>
</Mod>
EOF
cat > "$work/client/Client.cs" <<'EOF'
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

namespace Check.Client;

public sealed class Entry : IClientMod
{
    public void OnLoad(ModContext ctx) { }
}

[Overlay("check.client.panel")]
public sealed class Panel : Overlay
{
    public override object? Open(Intent intent) => new PanelView { Title = typeof(Core.MainMenu.MainMenuMod).Name };
}

public partial class PanelView : CenterContainer
{
    [Export] public string Title { get; set; } = "";
    [Signal] public delegate void ClosedEventHandler();

    public override void _Ready() => AddChild(new Label { Text = Title });
}
EOF
check "a client mod with a node type" "$work/client/Check.Client.csproj" --reference=Sadk.MainMenu,Sadk.Presentation,GodotSharp \
  --doc=Sadk.Engine.Intents.Overlay,Core.MainMenu.MainMenuMod,Godot.Node
cp -r "$work/client" "$work/client-nopartial"
sed -i 's/public partial class PanelView/public class PanelView/' "$work/client-nopartial/Client.cs"
check "a node type without partial" "$work/client-nopartial/Check.Client.csproj" --expect=GD0001

# 5: the example in the source repository
check "the example in the repository" "$repo/src/Sdk/example/Example.Tribe.csproj" --reference=Sadk.Engine \
  --doc=Sadk.Engine.Content.TribeDef,Sadk.Engine.Mods.ModContext

[ $failed -eq 0 ] && echo "sdk check: ok" || { echo "sdk check: FAILED" >&2; exit 1; }
