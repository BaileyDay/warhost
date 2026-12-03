@tool
extends RichTextEffect

var bbcode := "tmp_italic_offset"

func _process_custom_fx(char_fx: CharFXTransform) -> bool:
	char_fx.offset.x -= float(char_fx.env.get("shift", 0.0))
	return true
