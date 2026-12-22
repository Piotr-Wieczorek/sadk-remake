@tool
extends EditorExportPlugin
## What an exported game needs beside its executable, put there after Godot wrote the executable, its .pck and the
## assemblies, so every export is the whole game on every system:
## - engine/, the engine's own assets (shared shaders, skies, texts; the bottom layer of the file system), and base/, the base
##   game built into the engine (core.game, core.mainmenu, core.mapeditor), from the game project, where the build puts them;
## - mods/: the built mods of the project's mods/ (src/Mods, built with the game), then the source mods (SOURCE_MODS: plain .cs
##   files the game compiles when they load, to be read and changed, "for ease of use and for learning", the maintainer,
##   2026-10-28), each replacing a built copy of its id; every assembly a mod's mod.xml names must be there (a mod without its
##   code does not load: "cannot load its code: bin/<Mod>.dll not found in the mod", the maintainer's tester, 2026-12-11);
## - sdk/: README.md, surface.md, definitions.md, Mod.props, api/ (modapi.txt, breaking.md, migrating-0.4.md), the example mod, Godot's source generator and the read model's, which the game also runs over
##   source mods' client parts (docs/remake/mods.md §7.1); and the documentation of the packages the SDK references from data_
##   (Godot, Harmony), next to their dlls;
## - LICENSE.txt, the remake's licence, and licenses/: THIRD-PARTY-NOTICES.md (what the game includes by others, under which
##   licence), MoonSharp.txt (the Lua runtime's, src/Sadk.Lua/LICENSE) and Godot.txt (the engine's licence, its components'
##   copyrights and their licence texts, as this Godot names them);
## - on macOS, READ ME FIRST - macOS.txt (macos-read-me-first.txt beside this plugin): how to take the download mark off the
##   game folder once, without which macOS refuses the app (it is not notarized).
## On macOS the export is the app bundle (SAdK Remake.app: the executable, its .pck and a data_ folder per architecture) and
## the game folders lie beside it, where Boot.GameFolder looks for them; nothing is added inside the bundle (the packages'
## documentation is left out there), which tools/export-game.sh signs after the export (Godot's own signature is off in the
## preset: macOS 27 refused it), and an export to a .zip or .dmg, which would hold the bundle alone, is refused.
## The game's own folders and mods are replaced; settings.xml, profiles/ and mods the player added stay. A problem is an error
## of the export (tools/export-game.sh stops on it).
## GDScript, not C#: an editor plugin in C# loads only once the game's assembly is built, and an export from a fresh checkout
## (as tools/export-game.sh's scratch copy is) builds it only during the export, after the plugins were loaded.

## The macOS game's read-me beside the app bundle: its file in the game project and its name in the game folder.
const MACOS_README: Array[String] = ["addons/sadk_export/macos-read-me-first.txt", "READ ME FIRST - macOS.txt"]

## The mods shipped as sources, as folders of the repository.
const SOURCE_MODS: Array[String] = [
	"src/Mods/WarehouseBan", "src/Mods/AntiStall", "src/Mods/ScotsRoads", "src/Mods/Fleet", "src/Mods/Guild",
	"src/Mods/Heralds", "src/Mods/GarrisonSlots", "src/Mods/HighestFirst", "src/Mods/HumanWave", "src/Mods/Archery",
	"src/Mods/Alchemy", "src/Mods/Hill", "src/Mods/BalancePatch", "src/Mods/FirstPerson", "tests/TestMods/DemoMod",
	"tests/TestMods/CombatDemoMod",
]

## Mods an older export shipped that are gone or part of the engine now: the base game was a pair of mods before it moved into
## the engine (2026-10-22), refined a shipped mod until its fixes became core.game's (0.3), the map viewer a tool until the map
## editor took its layers over (0.3), sadk-mcp a shipped mod until 0.4; an old tools.mapviewer kept running from an export
## updated in place (2026-12-11).
const RETIRED_MODS: Array[String] = ["core.game", "core.mainmenu", "core.mapeditor", "refined", "tools.mapviewer", "sadk-mcp"]

var _path := ""
var _macos := false


func _get_name() -> String:
	return "SAdK game folders"


func _export_begin(features: PackedStringArray, _is_debug: bool, path: String, _flags: int) -> void:
	_path = path
	_macos = features.has("macos")


func _export_end() -> void:
	if _path.is_empty():
		return
	var project := ProjectSettings.globalize_path("res://").simplify_path()
	var exe := _path
	if exe.begins_with("res://"):
		exe = ProjectSettings.globalize_path(exe)
	elif not exe.is_absolute_path():
		exe = project.path_join(exe)
	_path = ""
	if _macos and exe.get_extension() != "app":
		push_error("export: %s: export the macOS game to a .app, the game folders lie beside it" % exe.get_file())
		return
	for problem in fill(project, exe.get_base_dir().simplify_path(), _macos):
		push_error("export: " + problem)


## Fills the export folder target from the game project (src/Sadk.Game) and the repository around it; returns the problems.
## bundle: the export is a macOS app bundle in target (its data_ folders inside it, left as they are).
func fill(project: String, target: String, bundle: bool) -> PackedStringArray:
	var problems := PackedStringArray()
	var repo := project.path_join("../..").simplify_path()
	var built := project.path_join("mods")
	var mods := target.path_join("mods")

	# the game's own copies go first: an export updated in place keeps nothing of the last one's
	for dir in ["engine", "base", "sdk", "licenses"]:
		_delete(target.path_join(dir))
	for id in RETIRED_MODS:
		_delete(mods.path_join(id))
	for id in _list(built, true):
		_delete(mods.path_join(id))

	for dir in ["engine", "base"]:
		var from := project.path_join(dir)
		if not DirAccess.dir_exists_absolute(from):
			problems.append("%s is missing: build the game first" % from)
			continue
		_copy(from, target.path_join(dir), [".gdignore"])
		print("export: %s/" % dir)

	DirAccess.make_dir_recursive_absolute(mods)
	if DirAccess.dir_exists_absolute(built):
		for id in _list(built, true):
			_copy(built.path_join(id), mods.path_join(id), [])
	else:
		problems.append("%s is missing: build the game first (it builds the mods)" % built)
	for dir in SOURCE_MODS:
		var from := repo.path_join(dir)
		if not DirAccess.dir_exists_absolute(from):
			problems.append("source mod %s is missing" % dir)
			continue
		var id := _source_mod(from, mods, problems)
		if not id.is_empty():
			print("export: mods/%s (sources)" % id)
	var assembly := RegEx.create_from_string("<(Simulation|Client)>([^<]*)</\\1>")
	for id in _list(mods, true):
		var manifest := mods.path_join(id).path_join("mod.xml")
		if not FileAccess.file_exists(manifest):
			continue
		for m in assembly.search_all(FileAccess.get_file_as_string(manifest)):
			if not FileAccess.file_exists(mods.path_join(id).path_join(m.get_string(2))):
				problems.append("mods/%s/%s is missing" % [id, m.get_string(2)])
	print("export: mods/ (%d)" % _list(mods, true).size())

	var sdk := target.path_join("sdk")
	var source := repo.path_join("src/Sdk")
	DirAccess.make_dir_recursive_absolute(sdk.path_join("analyzers"))
	for file in ["Mod.props", "README.md", "surface.md", "definitions.md"]:
		if DirAccess.copy_absolute(source.path_join(file), sdk.path_join(file)) != OK:
			problems.append("sdk/%s could not be copied" % file)
	_copy(source.path_join("example"), sdk.path_join("example"), ["bin", "obj"])
	# the marked surface line by line and its breaks (docs/remake/mod-surface.md §3.1 P4)
	_copy(source.path_join("api"), sdk.path_join("api"), [])
	var packages := OS.get_environment("NUGET_PACKAGES")
	if packages.is_empty():
		var home := OS.get_environment("USERPROFILE") if OS.get_name() == "Windows" else OS.get_environment("HOME")
		packages = home.path_join(".nuget/packages")
	var v := Engine.get_version_info()
	var version := "%d.%d.%d" % [v.major, v.minor, v.patch]
	var generator := packages.path_join("godot.sourcegenerators/%s/analyzers/dotnet/cs/Godot.SourceGenerators.dll" % version)
	if DirAccess.copy_absolute(generator, sdk.path_join("analyzers/Godot.SourceGenerators.dll")) != OK:
		problems.append("%s is missing: the SDK has no source generator" % generator)
	# the read model's generator (docs/remake/sim-boundary.md §4.4), which the game's build put into its own sdk/analyzers/
	var readmodel := repo.path_join("src/Sadk.Game/sdk/analyzers/Sadk.ReadModel.Generator.dll")
	if DirAccess.copy_absolute(readmodel, sdk.path_join("analyzers/Sadk.ReadModel.Generator.dll")) != OK:
		problems.append("%s is missing: the SDK has no read model generator (build Sadk.Game first)" % readmodel)
	# the slots' generator (docs/remake/mods.md §14: a mod's own rule gets its layer class), from the same folder
	var slots := repo.path_join("src/Sadk.Game/sdk/analyzers/Sadk.Slots.Generator.dll")
	if DirAccess.copy_absolute(slots, sdk.path_join("analyzers/Sadk.Slots.Generator.dll")) != OK:
		problems.append("%s is missing: the SDK has no slots generator (build Sadk.Game first)" % slots)
	# the game's analyzers (SADK1003: a mod's simulation code reads no setting by its name, mods.md §6.2), from the same folder
	var analyzers := repo.path_join("src/Sadk.Game/sdk/analyzers/Sadk.Analyzers.dll")
	if DirAccess.copy_absolute(analyzers, sdk.path_join("analyzers/Sadk.Analyzers.dll")) != OK:
		problems.append("%s is missing: the SDK has no analyzers (build Sadk.Game first)" % analyzers)
	print("export: sdk/")

	DirAccess.make_dir_recursive_absolute(target.path_join("licenses"))
	for pair in [["LICENSE", "LICENSE.txt"], ["THIRD-PARTY-NOTICES.md", "licenses/THIRD-PARTY-NOTICES.md"],
			["src/Sadk.Lua/LICENSE", "licenses/MoonSharp.txt"]]:
		if DirAccess.copy_absolute(repo.path_join(pair[0]), target.path_join(pair[1])) != OK:
			problems.append("%s could not be copied" % pair[1])
	var godot := FileAccess.open(target.path_join("licenses/Godot.txt"), FileAccess.WRITE)
	godot.store_string(_godot_licences())
	godot.close()
	print("export: LICENSE.txt, licenses/")
	if bundle:
		if DirAccess.copy_absolute(project.path_join(MACOS_README[0]), target.path_join(MACOS_README[1])) != OK:
			problems.append("%s could not be copied" % MACOS_README[1])
		print("export: " + MACOS_README[1])

	# the packages' documentation beside their dlls in data_ (Godot writes that folder before the export plugins end); not
	# in a macOS bundle, whose contents are the app's alone
	if bundle:
		print("export: the packages' documentation is left out (inside the app bundle)")
		return problems
	var data := ""
	for dir in _list(target, true):
		if dir.begins_with("data_"):
			data = target.path_join(dir)
	if data.is_empty():
		problems.append("no data_ folder beside the executable: the packages' documentation is left out")
		return problems
	DirAccess.copy_absolute(packages.path_join("godotsharp/%s/lib/net8.0/GodotSharp.xml" % version), data.path_join("GodotSharp.xml"))
	var harmony := data.path_join("0Harmony.dll")
	if FileAccess.file_exists(harmony):
		var bytes := FileAccess.get_file_as_bytes(harmony)
		for ver in _list(packages.path_join("harmonyx"), true):
			for lib in _list(packages.path_join("harmonyx").path_join(ver).path_join("lib"), true):
				var dll := packages.path_join("harmonyx").path_join(ver).path_join("lib").path_join(lib).path_join("0Harmony.dll")
				if FileAccess.file_exists(dll) and FileAccess.file_exists(dll.get_basename() + ".xml") and FileAccess.get_file_as_bytes(dll) == bytes:
					DirAccess.copy_absolute(dll.get_basename() + ".xml", data.path_join("0Harmony.xml"))
	print("export: %s/ documentation" % data.get_file())
	return problems


## Godot's licence as the engine gives it: its own text, then every component it includes with its copyrights and licence,
## then the texts of those licences.
func _godot_licences() -> String:
	var out := "Godot Engine %s\n\n%s\n" % [Engine.get_version_info()["string"], Engine.get_license_text()]
	out += "\nThird-party components of the engine\n====================================\n"
	for component in Engine.get_copyright_info():
		out += "\n%s\n" % component["name"]
		for part in component["parts"]:
			for line in part["copyright"]:
				out += "  Copyright (c) %s\n" % line
			out += "  License: %s\n" % part["license"]
	out += "\nLicence texts\n=============\n"
	var texts := Engine.get_license_info()
	for name in texts:
		out += "\n%s\n\n%s\n" % [name, texts[name]]
	return out


## A mod project as a source mod in mods (src/Sdk/README.md "Source mods"): mod.xml with its built simulation assembly
## (<Simulation>bin/….dll) as <SimulationSources>src/ and its built client assembly (<Client>bin/<name>.dll, the code in the
## project's Client/) as <ClientSources name="<name>">src/Client/; every .cs file below src/ (folders kept), the data as it is; no
## project files, bin/ or obj/. Returns the mod's id, or "" with the problem added.
func _source_mod(project: String, mods: String, problems: PackedStringArray) -> String:
	var manifest := project.path_join("mod.xml")
	if not FileAccess.file_exists(manifest):
		problems.append("%s has no mod.xml" % project)
		return ""
	var xml := FileAccess.get_file_as_string(manifest)
	if xml.contains("<ClientSources"):
		problems.append("%s is a source mod already" % project)
		return ""
	var clients := RegEx.create_from_string("<Client>").search_all(xml).size()
	if clients > 1:
		problems.append("%s names more than one client assembly" % project)
		return ""
	if clients == 1 and not DirAccess.dir_exists_absolute(project.path_join("Client")):
		problems.append("%s has a client assembly but no Client/ folder with its code" % project)
		return ""
	var found := RegEx.create_from_string("<Mod id=\"([^\"]*)\"").search(xml)
	if found == null or found.get_string(1).is_empty():
		problems.append("%s names no id" % manifest)
		return ""
	var id := found.get_string(1)
	var target := mods.path_join(id)
	_delete(target)
	DirAccess.make_dir_recursive_absolute(target.path_join("src"))
	xml = RegEx.create_from_string("<Simulation>bin/[^<]*\\.dll</Simulation>").sub(xml, "<SimulationSources>src/</SimulationSources>", true)
	xml = RegEx.create_from_string("<Client>bin/([^<]*)\\.dll</Client>").sub(xml, "<ClientSources name=\"$1\">src/Client/</ClientSources>", true)
	var out := FileAccess.open(target.path_join("mod.xml"), FileAccess.WRITE)
	out.store_string(xml)
	out.close()
	_source_files(project, target, "")
	return id


func _source_files(project: String, target: String, rel: String) -> void:
	var here := project.path_join(rel) if not rel.is_empty() else project
	for file in _list(here, false):
		var r := rel.path_join(file) if not rel.is_empty() else file
		if file.ends_with(".csproj") or r == "mod.xml":
			continue
		var to := target.path_join("src").path_join(r) if file.ends_with(".cs") else target.path_join(r)
		DirAccess.make_dir_recursive_absolute(to.get_base_dir())
		DirAccess.copy_absolute(here.path_join(file), to)
	for dir in _list(here, true):
		if dir != "bin" and dir != "obj":
			_source_files(project, target, rel.path_join(dir) if not rel.is_empty() else dir)


# a folder's files or folders, hidden ones included (engine/ and base/ hold a .gdignore); none when it does not exist
func _list(dir: String, folders: bool) -> PackedStringArray:
	var access := DirAccess.open(dir)
	if access == null:
		return PackedStringArray()
	access.include_hidden = true
	return access.get_directories() if folders else access.get_files()


func _delete(dir: String) -> void:
	if not DirAccess.dir_exists_absolute(dir):
		return
	for file in _list(dir, false):
		DirAccess.remove_absolute(dir.path_join(file))
	for sub in _list(dir, true):
		_delete(dir.path_join(sub))
	DirAccess.remove_absolute(dir)


# a folder copied, without the files and folders named in skip
func _copy(from: String, to: String, skip: Array) -> void:
	DirAccess.make_dir_recursive_absolute(to)
	for file in _list(from, false):
		if not skip.has(file):
			DirAccess.copy_absolute(from.path_join(file), to.path_join(file))
	for dir in _list(from, true):
		if not skip.has(dir):
			_copy(from.path_join(dir), to.path_join(dir), skip)
