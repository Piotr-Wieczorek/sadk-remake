@tool
extends EditorPlugin
## Registers the export plugin game_folders.gd, so every export of the game, from the editor's Export dialog or from
## --export-release (tools/export-game.sh), is a game that runs (switched on in project.godot).

var _export: EditorExportPlugin


func _enter_tree() -> void:
	_export = preload("game_folders.gd").new()
	add_export_plugin(_export)


func _exit_tree() -> void:
	remove_export_plugin(_export)
	_export = null
