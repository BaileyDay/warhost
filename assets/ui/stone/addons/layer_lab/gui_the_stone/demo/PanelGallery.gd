extends Control

## Panel gallery for the packaged addon and standalone verification project.
## Browse every UI panel included in this package with the toolbar at the top
## or the keyboard's left and right arrow keys.
##
## The build pipeline replaces `res://addons/layer_lab/gui_the_stone/scenes/panels` with the
## installed addon path, so this scene works from wherever the addon lives.

const PANEL_DIRECTORY := "res://addons/layer_lab/gui_the_stone/scenes/panels"

const SELFTEST_PREFIX := "--uiconvert-selftest="
const SELFTEST_REPORT_PREFIX := "--uiconvert-selftest-report="

@onready var panel_selector: OptionButton = %PanelSelector
@onready var panel_counter: Label = %PanelCounter
@onready var panel_host: Control = %PanelHost

var _panel_paths: Array[String] = []
var _current_panel: Node


func _ready() -> void:
	_collect_panels()
	%PreviousButton.pressed.connect(_show_previous)
	%NextButton.pressed.connect(_show_next)
	panel_selector.item_selected.connect(_show_panel)
	if not _panel_paths.is_empty():
		_show_panel(0)
	_run_selftest_if_requested()


func _unhandled_key_input(event: InputEvent) -> void:
	if not event.pressed or event.echo:
		return
	if event.is_action("ui_left"):
		_show_previous()
		get_viewport().set_input_as_handled()
	elif event.is_action("ui_right"):
		_show_next()
		get_viewport().set_input_as_handled()


func _collect_panels() -> void:
	_collect_panels_in(PANEL_DIRECTORY)
	_panel_paths.sort()
	for panel_path in _panel_paths:
		panel_selector.add_item(_display_name(panel_path))
	panel_selector.disabled = _panel_paths.is_empty()
	%PreviousButton.disabled = _panel_paths.is_empty()
	%NextButton.disabled = _panel_paths.is_empty()
	if _panel_paths.is_empty():
		panel_counter.text = "No panels"


func _collect_panels_in(directory_path: String) -> void:
	for file_name in DirAccess.get_files_at(directory_path):
		if file_name.ends_with(".tscn"):
			_panel_paths.append(directory_path.path_join(file_name))
	for child_directory in DirAccess.get_directories_at(directory_path):
		_collect_panels_in(directory_path.path_join(child_directory))


## Panels live in category folders, so show "Category / Panel" in the list.
func _display_name(panel_path: String) -> String:
	var panel_name := panel_path.get_file().get_basename()
	var category := panel_path.get_base_dir().get_file()
	if category.is_empty() or PANEL_DIRECTORY.ends_with(category):
		return panel_name
	return "%s / %s" % [category, panel_name]


func _show_previous() -> void:
	if _panel_paths.is_empty():
		return
	_show_panel(posmod(panel_selector.selected - 1, _panel_paths.size()))


func _show_next() -> void:
	if _panel_paths.is_empty():
		return
	_show_panel(posmod(panel_selector.selected + 1, _panel_paths.size()))


func _show_panel(index: int) -> void:
	if index < 0 or index >= _panel_paths.size():
		return
	if is_instance_valid(_current_panel):
		panel_host.remove_child(_current_panel)
		_current_panel.queue_free()
	var packed_scene := load(_panel_paths[index]) as PackedScene
	if packed_scene == null:
		panel_counter.text = "Load failed"
		return
	_current_panel = packed_scene.instantiate()
	panel_host.add_child(_current_panel)
	if _current_panel is Control:
		(_current_panel as Control).set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	panel_selector.select(index)
	panel_counter.text = "%d / %d" % [index + 1, _panel_paths.size()]


## Build-time verification hook. The release pipeline runs this demo headless
## with `--uiconvert-selftest=<expected panel count>` to prove the shipped
## package really loads and displays its panels. Without those arguments this
## does nothing, so normal use is unaffected.
func _run_selftest_if_requested() -> void:
	var expected := -1
	var report_path := ""
	for argument in OS.get_cmdline_user_args():
		if argument.begins_with(SELFTEST_PREFIX):
			expected = int(argument.trim_prefix(SELFTEST_PREFIX))
		elif argument.begins_with(SELFTEST_REPORT_PREFIX):
			report_path = argument.trim_prefix(SELFTEST_REPORT_PREFIX)
	if expected < 0:
		return
	_execute_selftest(expected, report_path)


func _execute_selftest(expected: int, report_path: String) -> void:
	await get_tree().process_frame
	await get_tree().process_frame

	var errors: Array[String] = []
	if _panel_paths.size() != expected:
		errors.append("Panel count mismatch: expected %d, found %d" % [expected, _panel_paths.size()])
	if PANEL_DIRECTORY.contains("__UICONVERT_"):
		errors.append("Panel directory token was not substituted: %s" % PANEL_DIRECTORY)

	var sample_indices: Array[int] = []
	if not _panel_paths.is_empty():
		for candidate in [0, _panel_paths.size() / 2, _panel_paths.size() - 1]:
			var index := int(candidate)
			if not sample_indices.has(index):
				sample_indices.append(index)

	var displayed: Array[String] = []
	for index in sample_indices:
		_show_panel(index)
		await get_tree().process_frame
		if not is_instance_valid(_current_panel) or _current_panel.get_parent() != panel_host:
			errors.append("Panel failed to display: %s" % _panel_paths[index])
			continue
		var displayed_size := Vector2.ZERO
		if _current_panel is Control:
			displayed_size = (_current_panel as Control).size
		if displayed_size.x <= 0.0 or displayed_size.y <= 0.0:
			errors.append("Panel has zero size: %s" % _panel_paths[index])
		displayed.append(_panel_paths[index].get_file().get_basename())

	var exit_code := 0 if errors.is_empty() else 1
	if not report_path.is_empty():
		DirAccess.make_dir_recursive_absolute(report_path.get_base_dir())
		var output := FileAccess.open(report_path, FileAccess.WRITE)
		if output != null:
			output.store_string(JSON.stringify({
				"status": "PASS" if exit_code == 0 else "FAIL",
				"panel_directory": PANEL_DIRECTORY,
				"expected_panel_count": expected,
				"collected_panel_count": _panel_paths.size(),
				"displayed_panels": displayed,
				"errors": errors,
			}, "  ") + "\n")
	if exit_code == 0:
		print("Selftest passed: %d panels, %d sampled" % [_panel_paths.size(), displayed.size()])
	else:
		for message in errors:
			push_error(message)
	get_tree().quit(exit_code)
