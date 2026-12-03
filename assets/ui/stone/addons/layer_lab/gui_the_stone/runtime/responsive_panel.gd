@tool
extends Control

const RICH_TEXT_ELLIPSIS_META := "ui_convert_richtext_ellipsis"

@export var design_size := Vector2(1080.0, 1920.0)
@export var scale_mode := "fit"

var _rich_text_ellipsis_states: Dictionary = {}
var _ui_sources: Dictionary = {}
var _ui_states: Dictionary = {}
var _ui_groups: Dictionary = {}
const UI_RADIAL_SHADER := """
shader_type canvas_item;
uniform float fill_amount = 1.0;
uniform int fill_origin = 0;
uniform int fill_degrees = 360;
uniform bool fill_clockwise = true;
void fragment() {
    vec2 pivot = vec2(0.5);
    float start = mod(0.5 - float(fill_origin) * 0.25 + 1.0, 1.0);
    float span = float(fill_degrees) / 360.0;
    if (fill_degrees == 90) {
        pivot = fill_origin == 0 ? vec2(0.0, 1.0) :
            (fill_origin == 1 ? vec2(0.0, 0.0) : (fill_origin == 2 ? vec2(1.0, 0.0) : vec2(1.0, 1.0)));
        start = float(fill_origin) * 0.25;
    } else if (fill_degrees == 180) {
        pivot = fill_origin == 0 ? vec2(0.5, 1.0) :
            (fill_origin == 1 ? vec2(0.0, 0.5) : (fill_origin == 2 ? vec2(0.5, 0.0) : vec2(1.0, 0.5)));
        start = mod(0.75 + float(fill_origin) * 0.25, 1.0);
    }
    vec2 delta = UV - pivot;
    float turn = mod(atan(delta.x, -delta.y) / 6.28318530718 + 1.0, 1.0);
    float progress = fill_clockwise ? mod(turn - start + 1.0, 1.0) : mod(start + span - turn + 1.0, 1.0);
    if (dot(delta, delta) < 0.00000001) progress = 0.0;
    COLOR.a *= (fill_amount > 0.000001 && progress <= fill_amount * span + 0.000001) ? 1.0 : 0.0;
}
"""

func _setup_interactions() -> void:
	if not has_meta("ui_convert_interaction_schema"):
		return
	_index_interactions(self)
	for key in _ui_sources:
		var source: Control = _ui_sources[key]
		var data: Dictionary = source.get_meta("ui_convert_interaction")
		var control: Control = null
		for child in source.get_children():
			if child.has_meta("ui_convert_interaction_control"):
				control = child
				break
		if control == null:
			continue
		var state := {"source": source, "control": control, "data": data}
		_ui_states[key] = state
		var target := _ui_source(data.get("target", ""))
		if target != null:
			state["target_color"] = target.self_modulate
			if target is TextureRect or target is NinePatchRect:
				state["target_texture"] = target.texture
		if control is BaseButton:
			state["draw_mode"] = control.get_draw_mode()
			state["last_pressed"] = bool(data.get("isOn", false))
			control.draw.connect(_ui_button_draw.bind(key))
			control.mouse_entered.connect(_ui_button_state.bind(key, "highlightedColor"))
			control.mouse_exited.connect(_ui_button_state.bind(key, "normalColor"))
			control.button_down.connect(_ui_button_state.bind(key, "pressedColor"))
			control.button_up.connect(_ui_button_state.bind(key, "normalColor"))
			control.focus_entered.connect(_ui_button_state.bind(key, "highlightedColor"))
			control.focus_exited.connect(_ui_button_state.bind(key, "normalColor"))
			if control is OptionButton:
				control.item_selected.connect(_ui_option_selected.bind(key))
				state["last_selected"] = int(data.get("value", 0))
				control.draw.connect(_ui_option_draw.bind(key))
			elif control.toggle_mode:
				var group_key := str(data.get("group", ""))
				if not group_key.is_empty():
					if not _ui_groups.has(group_key):
						var group := ButtonGroup.new()
						group.allow_unpress = bool(data.get("allowSwitchOff", false))
						_ui_groups[group_key] = group
					control.button_group = _ui_groups[group_key]
				control.toggled.connect(_ui_toggled.bind(key))
		elif control is Range:
			if control is VSlider and control.scale.y < 0:
				control.resized.connect(_ui_slider_resized.bind(control))
				_ui_slider_resized(control)
			var fill := _ui_source(data.get("fill", ""))
			var handle := _ui_source(data.get("handle", ""))
			if fill != null:
				state["fill_rect"] = fill.get_meta("ui_convert_range_original_rect", Rect2(fill.position, fill.size))
				state["fill_color"] = fill.get_meta("ui_convert_image_color", fill.self_modulate)
			if handle != null:
				state["handle_rect"] = Rect2(handle.position, handle.size)
			control.value_changed.connect(_ui_value_changed.bind(key))
			control.changed.connect(_ui_range_configuration_changed.bind(key))
			state["last_value"] = float(data.get("value", control.value))
			state["last_min"] = float(data.get("min", 0.0))
			state["last_max"] = float(data.get("max", 1.0))
			control.draw.connect(_ui_range_draw.bind(key))
		elif control is LineEdit or control is TextEdit:
			_ui_place_input(source, control)
			state["last_text"] = str(data.get("text", ""))
			control.draw.connect(_ui_input_draw.bind(key))
			var label := _ui_source(data.get("textNode", ""))
			state["input_color"] = Color.WHITE
			if label is Label:
				var settings: LabelSettings = label.label_settings
				if settings != null:
					if settings.font != null:
						control.add_theme_font_override("font", settings.font)
					control.add_theme_font_size_override("font_size", settings.font_size)
					state["input_color"] = settings.font_color * label.self_modulate
					control.add_theme_color_override("font_outline_color", settings.outline_color)
					control.add_theme_constant_override("outline_size", settings.outline_size)
				if control is LineEdit:
					control.alignment = label.horizontal_alignment
			elif label is RichTextLabel:
				control.add_theme_font_override("font", label.get_theme_font("normal_font"))
				control.add_theme_font_size_override("font_size", label.get_theme_font_size("normal_font_size"))
				state["input_color"] = label.get_theme_color("default_color") * label.self_modulate
			if label != null and label.size.x > 0.0 and label.size.y > 0.0:
				var transform := source.get_global_transform().affine_inverse() * label.get_global_transform()
				var box := transform * Rect2(Vector2.ZERO, label.size)
				for style_name in ["normal", "read_only", "focus"]:
					var style := control.get_theme_stylebox(style_name).duplicate() as StyleBox
					style.set_content_margin(SIDE_LEFT, maxf(0.0, box.position.x))
					style.set_content_margin(SIDE_TOP, maxf(0.0, box.position.y))
					style.set_content_margin(SIDE_RIGHT, maxf(0.0, source.size.x - box.end.x))
					style.set_content_margin(SIDE_BOTTOM, maxf(0.0, source.size.y - box.end.y))
					control.add_theme_stylebox_override(style_name, style)
			control.add_theme_color_override("caret_color", state.input_color)
			control.add_theme_color_override("font_color", Color.TRANSPARENT)
			control.add_theme_color_override("font_uneditable_color", Color.TRANSPARENT)
			control.add_theme_color_override("font_selected_color", Color.TRANSPARENT)
			control.focus_entered.connect(_ui_input_focus.bind(true, key))
			control.focus_exited.connect(_ui_input_focus.bind(false, key))
			if control is LineEdit:
				control.text_changed.connect(_ui_text_changed.bind(key))
			else:
				control.text_changed.connect(_ui_multiline_changed.bind(key))
		elif str(data.get("kind", "")) == "ScrollRect":
			state["dragging"] = false
			control.gui_input.connect(_ui_scroll_input.bind(key, control))

	for state in _ui_states.values():
		var source: Control = state.source
		var ancestor := source.get_parent()
		while ancestor != null and ancestor != self:
			var data: Dictionary = ancestor.get_meta("ui_convert_interaction", {})
			if str(data.get("kind", "")) == "ScrollRect":
				var control: Control = state.control
				control.gui_input.connect(_ui_scroll_input.bind(str(data.key), control))
				break
			ancestor = ancestor.get_parent()

func _ui_slider_resized(control: Control) -> void:
	control.pivot_offset = control.size * 0.5

func _ui_place_input(source: Control, control: Control) -> void:
	var position := source.get_child_count() - 1
	for child in source.get_children():
		if child != control and _ui_has_interactive_child(child):
			position = child.get_index() - 1
			break
	source.move_child(control, maxi(0, position))

func _ui_has_interactive_child(node: Node) -> bool:
	if node is Control and node.has_meta("ui_convert_interaction_control") and node.mouse_filter != Control.MOUSE_FILTER_IGNORE:
		return true
	for child in node.get_children():
		if _ui_has_interactive_child(child):
			return true
	return false

func _input(event: InputEvent) -> void:
	if Engine.is_editor_hint():
		return
	var focus := get_viewport().gui_get_focus_owner()
	if focus is VSlider and focus.scale.y < 0 and focus.editable:
		if event.is_action_pressed("ui_up") or event.is_action_pressed("ui_down"):
			var increment: float = focus.step if focus.step > 0 else (focus.max_value - focus.min_value) / 100.0
			focus.value += increment * (-1.0 if event.is_action_pressed("ui_up") else 1.0)
			get_viewport().set_input_as_handled()
	if (event is InputEventMouseButton and event.button_index == MOUSE_BUTTON_LEFT and not event.pressed) or (event is InputEventScreenTouch and not event.pressed):
		for state in _ui_states.values():
			if not state.has("dragging"):
				continue
			state.dragging = false
			var button = state.get("drag_button")
			if is_instance_valid(button) and button is BaseButton:
				button.set_deferred("disabled", bool(state.get("drag_was_disabled", false)))
			state.erase("drag_button")

func get_ui_controls(kind: String = "") -> Array[Control]:
	var result: Array[Control] = []
	for state in _ui_states.values():
		if kind.is_empty() or str(state.data.get("kind", "")) == kind:
			result.append(state.control)
	return result

func get_ui_control(artwork_path: NodePath) -> Control:
	var artwork := get_node_or_null(artwork_path)
	if artwork == null:
		return null
	for child in artwork.get_children():
		if child is Control and child.has_meta("ui_convert_interaction_control"):
			return child
	return null

func _index_interactions(node: Node) -> void:
	if node is Control and node.has_meta("ui_convert_interaction"):
		var data: Dictionary = node.get_meta("ui_convert_interaction")
		_ui_sources[str(data.get("key", ""))] = node
	for child in node.get_children():
		_index_interactions(child)

func _ui_source(key: String) -> Control:
	return _ui_sources.get(key) as Control

func _ui_button_draw(key: String) -> void:
	var state: Dictionary = _ui_states[key]
	var button: BaseButton = state.control
	if button.toggle_mode and button.button_pressed != bool(state.get("last_pressed", button.button_pressed)):
		_ui_toggled(button.button_pressed, key)
	var mode := button.get_draw_mode()
	if mode == int(state.get("draw_mode", mode)):
		return
	state.draw_mode = mode
	var color_name := "normalColor"
	if mode == BaseButton.DRAW_DISABLED:
		color_name = "disabledColor"
	elif mode == BaseButton.DRAW_PRESSED or mode == BaseButton.DRAW_HOVER_PRESSED:
		color_name = "pressedColor"
	elif mode == BaseButton.DRAW_HOVER:
		color_name = "highlightedColor"
	_ui_button_state(key, color_name)

func _ui_button_state(key: String, color_name: String) -> void:
	var state: Dictionary = _ui_states[key]
	var control: BaseButton = state.control
	var data: Dictionary = state.data
	var target := _ui_source(data.get("target", ""))
	if target == null:
		return
	if control.disabled:
		color_name = "disabledColor"
	if str(data.get("transition", "")) == "SpriteSwap":
		var source: Control = state.source
		var sprites: Dictionary = source.get_meta("ui_convert_button_sprites", {})
		var texture = sprites.get(color_name.replace("Color", "Sprite"), state.get("target_texture"))
		if texture != null and (target is TextureRect or target is NinePatchRect):
			target.texture = texture
		return
	if str(data.get("transition", "")) != "ColorTint":
		return
	var rgba: Array = data.get(color_name, [1.0, 1.0, 1.0, 1.0])
	var normal: Array = data.get("normalColor", [1.0, 1.0, 1.0, 1.0])
	var original: Color = state.get("target_color", Color.WHITE)
	var color := original
	for index in range(4):
		color[index] = original[index] * float(rgba[index]) / maxf(float(normal[index]), 0.0001)
	target.self_modulate = color

func _ui_toggled(enabled: bool, key: String) -> void:
	_ui_states[key]["last_pressed"] = enabled
	var data: Dictionary = _ui_states[key].data
	var graphic := _ui_source(data.get("graphic", ""))
	if graphic != null:
		graphic.self_modulate.a = float(data.get("graphicAlpha", 1.0)) if enabled else 0.0

func _ui_range_draw(key: String) -> void:
	var state: Dictionary = _ui_states[key]
	var control: Range = state.control
	if not is_equal_approx(control.value, float(state.last_value)) or not is_equal_approx(control.min_value, float(state.last_min)) or not is_equal_approx(control.max_value, float(state.last_max)):
		_ui_value_changed(control.value, key)

func _ui_range_configuration_changed(key: String) -> void:
	var control: Range = _ui_states[key].control
	_ui_value_changed(control.value, key)

func _ui_value_changed(value: float, key: String) -> void:
	_ui_states[key]["last_value"] = value
	var state: Dictionary = _ui_states[key]
	var data: Dictionary = state.data
	var control: Range = state.control
	state["last_min"] = control.min_value
	state["last_max"] = control.max_value
	var ratio := clampf((value - control.min_value) / maxf(control.max_value - control.min_value, 0.000001), 0.0, 1.0)
	if str(data.get("kind", "")) == "ProgressBar":
		_ui_set_image_fill(state.source, ratio)
		return
	var direction := int(data.get("direction", 0))
	var axis := 0 if direction < 2 else 1
	var reverse := direction == 1 or direction == 2
	var original_min := float(data.get("min", 0.0))
	var original_max := float(data.get("max", 1.0))
	var initial := clampf((float(data.get("value", 0)) - original_min) / maxf(original_max - original_min, 0.000001), 0.0, 1.0)
	var fill := _ui_source(data.get("fill", ""))
	if fill != null:
		if fill.has_meta("ui_convert_fill_config"):
			_ui_set_image_fill(fill, ratio)
		else:
			var original: Rect2 = state.fill_rect
			var extent: float = (fill.get_parent() as Control).size[axis]
			var size_now := original.size
			var position_now := original.position
			size_now[axis] = maxf(0.0, original.size[axis] + extent * (ratio - initial))
			if reverse:
				position_now[axis] += extent * (initial - ratio)
			fill.position = position_now
			# NinePatchRect는 margin 합을 최소 크기로 사용한다. 먼저 목표 크기에 맞춰
			# margin을 줄여야 작은 값으로 축소할 때 현재 margin에 막히지 않는다.
			_ui_update_dynamic_patch_margins(fill, size_now)
			fill.size = size_now
			var color: Color = state.fill_color
			color.a = 0.0 if size_now[axis] <= 0.0 else color.a
			fill.self_modulate = color
	var handle := _ui_source(data.get("handle", ""))
	if handle != null:
		var original: Rect2 = state.handle_rect
		var position_now := original.position
		var extent: float = (handle.get_parent() as Control).size[axis]
		position_now[axis] += extent * (ratio - initial) * (-1.0 if reverse else 1.0)
		_ui_move_with_linked_shadows(handle, position_now)


## Unity Shadow는 원본 Graphic의 sibling으로 변환된다. Slider처럼 런타임에
## 원본 위치를 바꾸는 경우 연결된 그림자에도 같은 이동량을 적용해야 한다.
func _ui_move_with_linked_shadows(source: Control, position_now: Vector2) -> void:
	var delta := position_now - source.position
	source.position = position_now
	if delta.is_zero_approx():
		return
	var parent := source.get_parent()
	if parent == null:
		return
	for sibling in parent.get_children():
		if sibling is Control and sibling != source \
				and str(sibling.get_meta("ui_convert_shadow_of", "")) == source.name:
			(sibling as Control).position += delta


## converter가 보존한 Unity sprite border를 현재 rect에 맞게 다시 조정한다.
## 초기값 0인 Slider fill은 변환 시 margin이 0~1px로 축소되므로, 폭이 커질 때
## 원래 margin을 복원하지 않으면 NinePatch 중앙부가 늘어나 캡이 왜곡된다.
func _ui_update_dynamic_patch_margins(source: Control, target_size: Vector2 = Vector2(-1, -1)) -> void:
	if not source is NinePatchRect or not source.has_meta("ui_convert_patch_margins"):
		return
	var raw: Vector4 = source.get_meta("ui_convert_patch_margins")
	var adjusted := raw
	var size_now := source.size if target_size.x < 0.0 or target_size.y < 0.0 else target_size
	var horizontal := raw.x + raw.z
	if horizontal > size_now.x + 0.01 and horizontal > 0.0:
		var ratio_x := size_now.x / horizontal
		adjusted.x *= ratio_x
		adjusted.z *= ratio_x
	var vertical := raw.y + raw.w
	if vertical > size_now.y + 0.01 and vertical > 0.0:
		var ratio_y := size_now.y / vertical
		adjusted.y *= ratio_y
		adjusted.w *= ratio_y
	var nine_patch := source as NinePatchRect
	nine_patch.patch_margin_left = roundi(adjusted.x)
	nine_patch.patch_margin_top = roundi(adjusted.y)
	nine_patch.patch_margin_right = roundi(adjusted.z)
	nine_patch.patch_margin_bottom = roundi(adjusted.w)


func _ui_set_image_fill(source: Control, ratio: float) -> void:
	if not source.has_meta("ui_convert_fill_config"):
		return
	var config: Dictionary = source.get_meta("ui_convert_fill_config")
	var method := str(config.get("method", ""))
	if method in ["Radial90", "Radial180", "Radial360"]:
		if not source.material is ShaderMaterial:
			var shader := Shader.new()
			shader.code = UI_RADIAL_SHADER
			var material := ShaderMaterial.new()
			material.shader = shader
			material.set_shader_parameter("fill_degrees", int(method.trim_prefix("Radial")))
			material.set_shader_parameter("fill_origin", int(config.get("origin", 0)))
			material.set_shader_parameter("fill_clockwise", bool(config.get("clockwise", true)))
			source.material = material
		elif not source.has_meta("ui_convert_runtime_fill_material"):
			source.material = source.material.duplicate()
		source.set_meta("ui_convert_runtime_fill_material", true)
		(source.material as ShaderMaterial).set_shader_parameter("fill_amount", ratio)
		return
	if method not in ["Horizontal", "Vertical"]:
		return
	var texture: Texture2D = source.get_meta("ui_convert_fill_texture")
	var rect: Rect2 = source.get_meta("ui_convert_fill_rect")
	var region := Rect2(Vector2.ZERO, texture.get_size())
	var axis := 0 if method == "Horizontal" else 1
	var origin := int(config.get("origin", 0))
	var reverse := origin == 1 if axis == 0 else origin == 0
	if reverse:
		region.position[axis] = region.size[axis] * (1.0 - ratio)
		rect.position[axis] += rect.size[axis] * (1.0 - ratio)
	region.size[axis] *= maxf(ratio, 0.000001)
	rect.size[axis] *= ratio
	var atlas := AtlasTexture.new()
	atlas.atlas = texture
	atlas.region = region
	source.set("texture", atlas)
	source.position = rect.position
	_ui_update_dynamic_patch_margins(source, rect.size)
	source.size = rect.size
	if not source.has_meta("ui_convert_runtime_fill_color"):
		source.set_meta("ui_convert_runtime_fill_color", source.get_meta("ui_convert_image_color", source.self_modulate))
	var color: Color = source.get_meta("ui_convert_runtime_fill_color")
	color.a = color.a if ratio > 0.0 else 0.0
	source.self_modulate = color

func _ui_option_draw(key: String) -> void:
	var state: Dictionary = _ui_states[key]
	var control: OptionButton = state.control
	if control.selected != int(state.last_selected):
		_ui_option_selected(control.selected, key)

func _ui_option_selected(index: int, key: String) -> void:
	_ui_states[key]["last_selected"] = index
	var data: Dictionary = _ui_states[key].data
	var options: Array = data.get("options", [])
	if index >= 0 and index < options.size():
		_ui_text_changed(str(options[index]), key)

func _ui_input_draw(key: String) -> void:
	var state: Dictionary = _ui_states[key]
	var value: String = state.control.text
	if value != str(state.last_text):
		_ui_text_changed(value, key)

func _ui_input_focus(focused: bool, key: String) -> void:
	var state: Dictionary = _ui_states[key]
	var control: Control = state.control
	var label := _ui_source(state.data.get("textNode", ""))
	if label != null:
		if focused:
			state["input_label_visible"] = label.visible
			label.visible = false
		else:
			label.visible = bool(state.get("input_label_visible", true))
	var color: Color = state.input_color if focused else Color.TRANSPARENT
	control.add_theme_color_override("font_color", color)
	control.add_theme_color_override("font_uneditable_color", color)
	control.add_theme_color_override("font_selected_color", Color.WHITE if focused else Color.TRANSPARENT)

func _ui_multiline_changed(key: String) -> void:
	var input: TextEdit = _ui_states[key].control
	var data: Dictionary = _ui_states[key].data
	var limit := int(data.get("characterLimit", 0))
	if limit > 0 and input.text.length() > limit:
		input.text = input.text.left(limit)
	_ui_text_changed(input.text, key)

func _ui_text_changed(value: String, key: String) -> void:
	_ui_states[key]["last_text"] = value
	var data: Dictionary = _ui_states[key].data
	var label := _ui_source(data.get("textNode", ""))
	if label is Label or label is RichTextLabel:
		if label is RichTextLabel:
			label.bbcode_enabled = false
		label.text = "•".repeat(value.length()) if bool(data.get("secret", false)) else value
	var placeholder := _ui_source(data.get("placeholder", ""))
	if placeholder != null:
		placeholder.visible = value.is_empty()

func _ui_scroll_input(event: InputEvent, key: String, receiver: Control) -> void:
	var state: Dictionary = _ui_states[key]
	var data: Dictionary = state.data
	if not bool(data.get("enabled", true)):
		return
	var content := _ui_source(data.get("content", ""))
	var viewport := _ui_source(data.get("viewport", ""))
	if content == null or viewport == null:
		return
	var delta := Vector2.ZERO
	if event is InputEventMouseButton:
		if event.button_index == MOUSE_BUTTON_LEFT:
			state.dragging = event.pressed
			if event.pressed:
				state["drag_distance"] = 0.0
				if receiver is BaseButton:
					state["drag_button"] = receiver
					state["drag_was_disabled"] = receiver.disabled
		elif event.pressed and event.button_index in [MOUSE_BUTTON_WHEEL_UP, MOUSE_BUTTON_WHEEL_DOWN]:
			delta.y = float(data.get("sensitivity", 20)) * (1.0 if event.button_index == MOUSE_BUTTON_WHEEL_UP else -1.0)
			if bool(data.get("horizontal", false)) and not bool(data.get("vertical", false)):
				delta = Vector2(delta.y, 0.0)
	elif event is InputEventScreenTouch:
		state.dragging = event.pressed
		if event.pressed:
			state["drag_distance"] = 0.0
	elif event is InputEventMouseMotion and state.dragging:
		delta = event.relative
	elif event is InputEventScreenDrag and state.dragging:
		delta = event.relative
	if delta.is_zero_approx():
		return
	if event is InputEventMouseMotion or event is InputEventScreenDrag:
		state["drag_distance"] = float(state.get("drag_distance", 0.0)) + delta.length()
		if float(state.drag_distance) < 6.0:
			return
		var button = state.get("drag_button")
		if is_instance_valid(button) and button is BaseButton:
			button.disabled = true
	var position_now := content.position
	if bool(data.get("horizontal", false)) and content.size.x > viewport.size.x:
		position_now.x = clampf(position_now.x + delta.x, minf(0, viewport.size.x - content.size.x), 0)
	if bool(data.get("vertical", false)) and content.size.y > viewport.size.y:
		position_now.y = clampf(position_now.y + delta.y, minf(0, viewport.size.y - content.size.y), 0)
	content.position = position_now

func _ready() -> void:
	_setup_interactions()
	resized.connect(_apply_responsive_layout)
	_apply_responsive_layout()
	call_deferred("_setup_rich_text_ellipsis")

func _notification(what: int) -> void:
	if what == NOTIFICATION_RESIZED:
		_apply_responsive_layout()

func _apply_responsive_layout() -> void:
	var canvas := get_node_or_null("DesignCanvas") as Control
	if canvas == null:
		return

	var available := size
	if not (get_parent() is Control):
		available = get_viewport_rect().size
	if available.x <= 0.0 or available.y <= 0.0:
		available = get_viewport_rect().size
	if available.x <= 0.0 or available.y <= 0.0 or design_size.x <= 0.0 or design_size.y <= 0.0:
		return

	var scale_x := available.x / design_size.x
	var scale_y := available.y / design_size.y
	var uniform_scale := minf(scale_x, scale_y)
	if scale_mode == "cover":
		uniform_scale = maxf(scale_x, scale_y)
	elif scale_mode == "width":
		uniform_scale = scale_x
	elif scale_mode == "height":
		uniform_scale = scale_y
	elif scale_mode == "none":
		uniform_scale = 1.0

	var canvas_position := (available - (design_size * uniform_scale)) * 0.5
	_apply_canvas_transform(canvas, uniform_scale, canvas_position)
	var unmasked_canvas := get_node_or_null("UnmaskedCanvas") as Control
	if unmasked_canvas != null:
		_apply_canvas_transform(unmasked_canvas, uniform_scale, canvas_position)

func _apply_canvas_transform(canvas: Control, uniform_scale: float, canvas_position: Vector2) -> void:
	canvas.size = design_size
	canvas.scale = Vector2(uniform_scale, uniform_scale)
	canvas.position = canvas_position

func _setup_rich_text_ellipsis() -> void:
	_register_rich_text_ellipsis(self)

func _register_rich_text_ellipsis(node: Node) -> void:
	if node is RichTextLabel and node.has_meta(RICH_TEXT_ELLIPSIS_META):
		var label := node as RichTextLabel
		var instance_id := label.get_instance_id()
		_rich_text_ellipsis_states[instance_id] = {
			"source": label.text,
			"rendered": label.text,
			"scheduled": false,
		}
		label.resized.connect(_schedule_rich_text_ellipsis.bind(label))
		label.finished.connect(_rich_text_ellipsis_finished.bind(label))
		_schedule_rich_text_ellipsis(label)
	for child in node.get_children():
		_register_rich_text_ellipsis(child)

func _rich_text_ellipsis_finished(label: RichTextLabel) -> void:
	if not is_instance_valid(label):
		return
	var instance_id := label.get_instance_id()
	if not _rich_text_ellipsis_states.has(instance_id):
		return
	var state: Dictionary = _rich_text_ellipsis_states[instance_id]
	if label.text != str(state.get("rendered", "")):
		state["source"] = label.text
		_rich_text_ellipsis_states[instance_id] = state
	_schedule_rich_text_ellipsis(label)

func _schedule_rich_text_ellipsis(label: RichTextLabel) -> void:
	if not is_instance_valid(label):
		return
	var instance_id := label.get_instance_id()
	if not _rich_text_ellipsis_states.has(instance_id):
		return
	var state: Dictionary = _rich_text_ellipsis_states[instance_id]
	if bool(state.get("scheduled", false)):
		return
	state["scheduled"] = true
	_rich_text_ellipsis_states[instance_id] = state
	call_deferred("_refresh_rich_text_ellipsis", label)

func _refresh_rich_text_ellipsis(label: RichTextLabel) -> void:
	if not is_instance_valid(label):
		return
	var instance_id := label.get_instance_id()
	if not _rich_text_ellipsis_states.has(instance_id):
		return
	var state: Dictionary = _rich_text_ellipsis_states[instance_id]
	state["scheduled"] = false
	var source := str(state.get("source", label.text))
	var rendered := _ellipsize_rich_text(label, source)
	state["rendered"] = rendered
	_rich_text_ellipsis_states[instance_id] = state
	if label.text != rendered:
		label.text = rendered

func _ellipsize_rich_text(label: RichTextLabel, source: String) -> String:
	if label.size.x <= 0.0:
		return source
	var plain_text := _bbcode_plain_text(source)
	var font := label.get_theme_font("normal_font")
	var font_size := label.get_theme_font_size("normal_font_size")
	if font == null or font_size <= 0:
		return source
	if font.get_string_size(plain_text, HORIZONTAL_ALIGNMENT_LEFT, -1, font_size).x <= label.size.x + 0.5:
		return source
	var low := 0
	var high := plain_text.length()
	while low < high:
		var middle := int((low + high + 1) / 2)
		var candidate := plain_text.substr(0, middle) + "…"
		if font.get_string_size(candidate, HORIZONTAL_ALIGNMENT_LEFT, -1, font_size).x <= label.size.x:
			low = middle
		else:
			high = middle - 1
	return _bbcode_visible_prefix(source, low, "…")

func _bbcode_plain_text(source: String) -> String:
	var output := ""
	var index := 0
	while index < source.length():
		if source.substr(index, 1) == "[":
			var closing := source.find("]", index + 1)
			if closing >= 0:
				var tag := source.substr(index + 1, closing - index - 1).strip_edges().to_lower()
				if tag == "br" or tag == "br/":
					output += "\n"
				elif tag == "lb":
					output += "["
				elif tag == "rb":
					output += "]"
				index = closing + 1
				continue
		output += source.substr(index, 1)
		index += 1
	return output

func _bbcode_visible_prefix(source: String, visible_limit: int, suffix: String = "") -> String:
	var output := ""
	var open_tags: Array[String] = []
	var visible_count := 0
	var index := 0
	while index < source.length() and visible_count < visible_limit:
		if source.substr(index, 1) == "[":
			var closing := source.find("]", index + 1)
			if closing >= 0:
				var whole_tag := source.substr(index, closing - index + 1)
				var tag_body := source.substr(index + 1, closing - index - 1).strip_edges()
				var tag_name := tag_body.trim_prefix("/").split("=", true, 1)[0].to_lower()
				output += whole_tag
				if tag_body.begins_with("/"):
					for open_index in range(open_tags.size() - 1, -1, -1):
						if open_tags[open_index] == tag_name:
							open_tags.remove_at(open_index)
							break
				elif tag_name not in ["br", "lb", "rb", "img", "hr"] and not tag_body.ends_with("/"):
					open_tags.append(tag_name)
				index = closing + 1
				continue
		output += source.substr(index, 1)
		visible_count += 1
		index += 1
	output += suffix
	for open_index in range(open_tags.size() - 1, -1, -1):
		output += "[/%s]" % open_tags[open_index]
	return output
