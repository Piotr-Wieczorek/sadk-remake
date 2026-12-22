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
#   5. the example in the source repository (src/Sdk/example, built against the repository's projects): no errors;
#   6. every source mod in the game's mods/ folder (a mod.xml with <SimulationSources> or <ClientSources>), built with
#      `dotnet build` against the same sdk/Mod.props, a project per part as the game compiles them (the simulation part
#      without Godot and without src/Client/, the client part with its simulation part and the parts of the source mods
#      it requires): no errors.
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
checks=()
check() {   # check <name> <project> <SdkCheck options...>: in the background; report prints them in their order
  local name=$1 project=$2 out="$work/check-${#checks[@]}"
  shift 2
  {
    echo "== $name"
    # the editor restores a project when it opens it; the workspace does not
    if ! dotnet restore "$project" -p:CopyModToGame=false -v quiet -nologo > "$out.restore" 2>&1; then
      sed 's|^|   |' "$out.restore"; touch "$out.failed"
    elif ! dotnet "$work/tool/SdkCheck.dll" "$project" -p:CopyModToGame=false "$@" | sed "s|$work|…|g; s|^|   |"; then touch "$out.failed"; fi
  } > "$out" 2>&1 &
  checks+=("$out")
}
report() {
  wait
  local out
  for out in "${checks[@]}"; do cat "$out"; if [ -e "$out.failed" ]; then failed=1; fi; done
}

# 1, 2: the example, as a mod author copies it out of the game folder
cp -r "$game/sdk/example" "$work/tribe"
sed -i "s|<Import Project=\"../Mod.props\" />|<Import Project=\"$game/sdk/Mod.props\" />|" "$work/tribe/Example.Tribe.csproj"
cp -r "$work/tribe" "$work/tribe-typo"
check "example as shipped" "$work/tribe/Example.Tribe.csproj" --reference=Sadk.Engine \
  --doc=Sadk.Engine.Content.TribeDef,Sadk.Engine.Mods.ModContext,HarmonyLib.Harmony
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
cp -r "$work/client" "$work/client-nopartial"
check "a client mod with a node type" "$work/client/Check.Client.csproj" --reference=Sadk.MainMenu,Sadk.Presentation,GodotSharp \
  --doc=Sadk.Engine.Intents.Overlay,Core.MainMenu.MainMenuMod,Godot.Node
sed -i 's/public partial class PanelView/public class PanelView/' "$work/client-nopartial/Client.cs"
check "a node type without partial" "$work/client-nopartial/Check.Client.csproj" --expect=GD0001

# 5: the example in the source repository
check "the example in the repository" "$repo/src/Sdk/example/Example.Tribe.csproj" --reference=Sadk.Engine \
  --doc=Sadk.Engine.Content.TribeDef,Sadk.Engine.Mods.ModContext
report

# 6: the source mods, built against the game's SDK by projects outside the game folder (ModRoot names the mod's folder in
# mods/, so a build copies nothing)
sources=()
shopt -s nullglob
for manifest in "$game"/mods/*/mod.xml; do
  if grep -q '<SimulationSources>\|<ClientSources' "$manifest"; then sources+=("$(basename "$(dirname "$manifest")")"); fi
done
shopt -u nullglob
for id in "${sources[@]}"; do
  mod="$game/mods/$id"
  requires=$(grep -o '<Requires id="[^"]*"' "$mod/mod.xml" | sed 's/.*id="//; s/"$//' || true)
  refs_sim="" refs_client=""
  for dep in $requires; do
    [ -f "$game/mods/$dep/mod.xml" ] || continue
    if grep -q '<SimulationSources>' "$game/mods/$dep/mod.xml"; then
      refs_sim+="    <ProjectReference Include=\"$work/sources/$dep/sim/$dep.csproj\" Private=\"false\" />"$'\n'
    fi
    if grep -q '<ClientSources' "$game/mods/$dep/mod.xml"; then
      refs_client+="    <ProjectReference Include=\"$work/sources/$dep/client/$dep.Client.csproj\" Private=\"false\" />"$'\n'
    fi
  done
  if grep -q '<SimulationSources>' "$mod/mod.xml"; then
    mkdir -p "$work/sources/$id/sim"
    cat > "$work/sources/$id/sim/$id.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <ModId>$id</ModId>
    <ModRoot>$mod/</ModRoot>
    <ModUsesGodot>false</ModUsesGodot>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <Import Project="$game/sdk/Mod.props" />
  <ItemGroup>
    <Compile Include="$mod/src/**/*.cs" Exclude="$mod/src/Client/**" />
$refs_sim  </ItemGroup>
</Project>
EOF
  fi
  if grep -q '<ClientSources' "$mod/mod.xml"; then
    mkdir -p "$work/sources/$id/client"
    own=""
    if [ -f "$work/sources/$id/sim/$id.csproj" ]; then
      own="    <ProjectReference Include=\"$work/sources/$id/sim/$id.csproj\" Private=\"false\" />"
    fi
    cat > "$work/sources/$id/client/$id.Client.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <ModId>$id</ModId>
    <ModRoot>$mod/</ModRoot>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <Import Project="$game/sdk/Mod.props" />
  <ItemGroup>
    <Compile Include="$mod/src/Client/**/*.cs" />
$own
$refs_sim$refs_client  </ItemGroup>
</Project>
EOF
  fi
done
# (all in one build: a build of its own for each took three seconds apiece, most of it the start)
if [ ${#sources[@]} -gt 0 ]; then
  echo "== source mods: ${sources[*]}"
  { echo "<Solution>"
    for project in "$work/sources"/*/*/*.csproj; do echo "  <Project Path=\"${project#"$work/"}\" />"; done
    echo "</Solution>"
  } > "$work/sources.slnx"
  if dotnet build "$work/sources.slnx" -v quiet -nologo -clp:ErrorsOnly > "$work/source-build.log" 2>&1; then echo "   ok"
  else
    sort -u "$work/source-build.log" | sed "s|$work|…|g; s|^|   |"
    failed=1
  fi
fi
[ ${#sources[@]} -gt 0 ] || echo "== no source mods in $game/mods"

[ $failed -eq 0 ] && echo "sdk check: ok" || { echo "sdk check: FAILED" >&2; exit 1; }
