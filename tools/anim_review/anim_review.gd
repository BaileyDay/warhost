extends SceneTree
# Animation review harness for the soldier shader. Tooling, not game code.
#
# Draws the soldier models the way view/SoldierLayer.cs does (one MultiMesh, the soldier
# shader, the same packed instance data) but with the state chosen by hand, and saves
# contact sheets so every frame of an animation can be looked at side by side.
# See README.md beside this file for the commands.

const UNITS := [
	{"name": "human", "path": "res://assets/units/human_farmer.glb", "paint": "res://assets/units/human_farmer.png", "bones": "res://assets/units/human_farmer_anim.exr", "style": 1, "team": 0, "dur": 0.36, "cd": 10},
	{"name": "orc", "path": "res://assets/units/orc_brute.glb", "paint": "res://assets/units/orc_brute.png", "bones": "res://assets/units/orc_brute_anim.exr", "style": 2, "team": 1, "dur": 0.50, "cd": 16},
	{"name": "elf", "path": "res://assets/units/elf_dancer.glb", "paint": "res://assets/units/elf_dancer.png", "bones": "res://assets/units/elf_dancer_anim.exr", "style": 3, "team": 2, "dur": 0.24, "cd": 5},
	{"name": "human_archer", "path": "res://assets/units/human_bowman.glb", "paint": "res://assets/units/human_bowman.png", "bones": "res://assets/units/human_bowman_anim.exr", "style": 4, "team": 0, "dur": 0.60, "cd": 64},
	{"name": "orc_archer", "path": "res://assets/units/orc_thrower.glb", "paint": "res://assets/units/orc_thrower.png", "bones": "res://assets/units/orc_thrower_anim.exr", "style": 5, "team": 1, "dur": 0.60, "cd": 76},
	{"name": "elf_archer", "path": "res://assets/units/elf_bowman.glb", "paint": "res://assets/units/elf_bowman.png", "bones": "res://assets/units/elf_bowman_anim.exr", "style": 6, "team": 2, "dur": 0.50, "cd": 48},
	{"name": "human_rider", "path": "res://assets/units/human_rider.glb", "style": 7, "team": 0, "dur": 0.36, "cd": 11},
	{"name": "orc_rider", "path": "res://assets/units/orc_rider.glb", "style": 8, "team": 1, "dur": 0.44, "cd": 14},
	{"name": "elf_rider", "path": "res://assets/units/elf_rider.glb", "style": 9, "team": 2, "dur": 0.28, "cd": 7},
	{"name": "goblin", "path": "res://assets/units/goblin.glb", "style": 10, "team": 8, "dur": 0.28, "cd": 8},
	{"name": "goblin_shaman", "path": "res://assets/units/goblin_shaman.glb", "style": 11, "team": 8, "dur": 0.50, "cd": 46},
	# The farmer as he is drawn far from the camera and once he has fallen (SoldierLayer.UnitFarPaths). Not in the default list: ask for it by name.
	{"name": "human_far", "path": "res://assets/units/human_farmer_far.glb", "paint": "res://assets/units/human_farmer_far.png", "bones": "res://assets/units/human_farmer_anim.exr", "style": 1, "team": 0, "dur": 0.36, "cd": 10},
	{"name": "human_archer_far", "path": "res://assets/units/human_bowman_far.glb", "paint": "res://assets/units/human_bowman_far.png", "bones": "res://assets/units/human_bowman_anim.exr", "style": 4, "team": 0, "dur": 0.60, "cd": 64},
	{"name": "orc_far", "path": "res://assets/units/orc_brute_far.glb", "paint": "res://assets/units/orc_brute_far.png", "bones": "res://assets/units/orc_brute_anim.exr", "style": 2, "team": 1, "dur": 0.50, "cd": 16},
	{"name": "elf_far", "path": "res://assets/units/elf_dancer_far.glb", "paint": "res://assets/units/elf_dancer_far.png", "bones": "res://assets/units/elf_dancer_anim.exr", "style": 3, "team": 2, "dur": 0.24, "cd": 5},
	{"name": "elf_archer_far", "path": "res://assets/units/elf_bowman_far.glb", "paint": "res://assets/units/elf_bowman_far.png", "bones": "res://assets/units/elf_bowman_anim.exr", "style": 6, "team": 2, "dur": 0.50, "cd": 48},
	{"name": "orc_archer_far", "path": "res://assets/units/orc_thrower_far.glb", "paint": "res://assets/units/orc_thrower_far.png", "bones": "res://assets/units/orc_thrower_anim.exr", "style": 5, "team": 1, "dur": 0.60, "cd": 76},
]

const TEAM_COLORS := [
	Color(0.22, 0.48, 1.00), Color(1.00, 0.27, 0.22), Color(0.10, 0.95, 0.60), Color(0.95, 0.78, 0.25),
	Color(0.66, 0.38, 0.96), Color(1.00, 0.55, 0.12), Color(1.00, 0.48, 0.76), Color(0.92, 0.92, 0.92),
	Color(0.86, 0.36, 0.10),
]

# Direction from what is looked at to the camera. The soldier faces +x.
const VIEW_DIRS := {
	"side": Vector3(0.0, 0.0, 1.0),          # profile, facing right
	"side2": Vector3(0.0, 0.0, -1.0),        # the other profile, facing left
	"front": Vector3(1.0, 0.28, 0.65),       # three-quarter front
	"back": Vector3(-1.0, 0.28, 0.65),       # three-quarter back
	"top": Vector3(0.0, 1.0, 0.0),           # straight down, facing up the picture
	"game": Vector3(-0.35, 0.72, 0.60),      # about where the strategy camera sits: 46 degrees up, behind and to one side
	"game2": Vector3(0.35, 0.72, 0.60),      # the same, from in front
}

# SoldierLayer.CoreMin / CoreMax, by model (idle_style - 1).
const CORE_MIN := [
	Vector3(-0.22, 0, -0.25), Vector3(-0.20, 0, -0.32), Vector3(-0.14, 0, -0.22),
	Vector3(-0.24, 0, -0.25), Vector3(-0.18, 0, -0.26), Vector3(-0.16, 0, -0.20),
	Vector3(-0.85, 0, -0.30), Vector3(-0.85, 0, -0.30), Vector3(-0.75, 0, -0.28),
	Vector3(-0.14, 0, -0.20), Vector3(-0.15, 0, -0.22),
]
const CORE_MAX := [
	Vector3(0.25, 1.48, 0.25), Vector3(0.27, 1.52, 0.32), Vector3(0.17, 1.46, 0.22),
	Vector3(0.22, 1.50, 0.25), Vector3(0.20, 1.45, 0.26), Vector3(0.16, 1.42, 0.20),
	Vector3(0.85, 1.35, 0.30), Vector3(0.85, 1.30, 0.30), Vector3(0.75, 1.33, 0.28),
	Vector3(0.22, 1.08, 0.20), Vector3(0.25, 1.25, 0.22),
]

var out_dir := "/tmp/anim_review"
var shader_path := "res://view/shaders/soldier.gdshader"
var mode := "sheets"
var unit_names: Array = ["human", "orc", "elf", "human_archer", "orc_archer", "elf_archer", "human_rider", "orc_rider", "elf_rider", "goblin", "goblin_shaman"]
var states: Array = []
var views: Array = []
var cell := Vector2i(200, 250)
var cols := 8
var samples := -1
var step := -1
var instance_id := 7
var zoom := 1.0
var center_override = null
var radius_override := -1.0
var style_override := -1
var team_override := -1
var dummy_at := -1.0
var poses: Array = [11, 87, 142]
var blood := 0.0
var crowd_size := Vector2i(1600, 900)
var crowd_dist := 30.0
var crowd_yaw := 0.0
var crowd_count := Vector2i(10, 6)
var frames := 4
var tag := ""

var _shader: Shader
var _world: Node3D
var _viewports: Dictionary = {}
var _frame := 0
var _report: PackedStringArray = []

# Serving: with --serve=FOLDER the harness stays open and runs every FOLDER/*.job it
# finds (one argument per line), so many callers share one window instead of opening one each.
var _serve_dir := ""
var _busy := false
var _job_name := ""
var _job_started := 0
var _job_serial := 0


func _initialize() -> void:
	root.size = Vector2i(360, 120)
	root.title = "Warhost animation review"
	DisplayServer.window_set_flag(DisplayServer.WINDOW_FLAG_NO_FOCUS, true)
	_build_world()
	for a in OS.get_cmdline_user_args():
		if a.begins_with("--serve="):
			_serve_dir = a.substr(8)
	if _serve_dir != "":
		DirAccess.make_dir_recursive_absolute(_serve_dir)
		print("Serving jobs from ", _serve_dir)
	else:
		_run_once()


func _process(_delta: float) -> bool:
	_frame += 1
	if _serve_dir == "":
		return false
	if _busy:
		# A job whose script hit an error never finishes: give up on it and carry on.
		if Time.get_ticks_msec() - _job_started > 120000:
			_finish_job("FAILED: the job stopped without finishing (script error or took over 120 s). See server.log.")
		return false
	if FileAccess.file_exists(_serve_dir + "/quit"):
		DirAccess.remove_absolute(_serve_dir + "/quit")
		return true
	var jobs: Array = []
	for f in DirAccess.get_files_at(_serve_dir):
		if f.ends_with(".job"):
			jobs.append(f)
	if jobs.is_empty():
		OS.delay_msec(80)
		return false
	jobs.sort()
	var file: String = jobs[0]
	var text := FileAccess.get_file_as_string(_serve_dir + "/" + file)
	DirAccess.remove_absolute(_serve_dir + "/" + file)
	_job_name = file.trim_suffix(".job")
	_busy = true
	_job_started = Time.get_ticks_msec()
	_job_serial += 1
	var args: Array = []
	for line in text.split("\n"):
		if line.strip_edges() != "":
			args.append(line.strip_edges())
	print("=== JOB ", _job_name, " BEGIN ", args)
	_run_job(args, _job_serial)
	return false


func _finish_job(status: String) -> void:
	var f := FileAccess.open(_serve_dir + "/" + _job_name + ".done", FileAccess.WRITE)
	if f != null:
		f.store_string("\n".join(_report) + "\n" + status + "\n")
		f.close()
	print("=== JOB ", _job_name, " END ", status)
	_busy = false


func _run_job(args: Array, serial: int) -> void:
	var ok := await _run(args)
	if serial == _job_serial and _busy:
		_finish_job("OK" if ok else "FAILED")


func _run_once() -> void:
	var ok := await _run(Array(OS.get_cmdline_user_args()))
	for line in _report:
		print(line)
	quit(0 if ok else 1)


func _say(line: String) -> void:
	_report.append(line)


func _run(args: Array) -> bool:
	_report = []
	_reset_options()
	_parse_args(args)
	DirAccess.make_dir_recursive_absolute(out_dir)

	var code := FileAccess.get_file_as_string(shader_path)
	if code == "":
		_say("ERROR: cannot read shader " + shader_path)
		return false
	_shader = Shader.new()
	_shader.code = code
	await process_frame
	await process_frame
	if _shader.get_shader_uniform_list().is_empty():
		_say("ERROR: SHADER FAILED TO COMPILE: " + shader_path + " (the compiler's message with the line number is in the harness log)")
		return false

	if mode == "crowd":
		await _run_crowd()
	else:
		await _run_sheets()
	for k in _viewports.keys():
		_viewports[k]["vp"].queue_free()
	_viewports.clear()
	_say("Done. Output in " + out_dir)
	return true


func _reset_options() -> void:
	out_dir = "/tmp/anim_review"
	shader_path = "res://view/shaders/soldier.gdshader"
	mode = "sheets"
	unit_names = ["human", "orc", "elf", "human_archer", "orc_archer", "elf_archer", "human_rider", "orc_rider", "elf_rider", "goblin", "goblin_shaman"]
	states = []
	views = []
	cell = Vector2i(200, 250)
	cols = 8
	samples = -1
	step = -1
	instance_id = 7
	zoom = 1.0
	center_override = null
	radius_override = -1.0
	style_override = -1
	team_override = -1
	dummy_at = -1.0
	poses = [11, 87, 142]
	blood = 0.0
	crowd_size = Vector2i(1600, 900)
	crowd_dist = 30.0
	crowd_yaw = 0.0
	crowd_count = Vector2i(10, 6)
	frames = 4
	tag = ""


func _parse_args(args: Array) -> void:
	for a in args:
		var kv: PackedStringArray = a.split("=", true, 1)
		var k := kv[0]
		var v := kv[1] if kv.size() > 1 else ""
		match k:
			"--out": out_dir = v
			"--shader": shader_path = v
			"--mode": mode = v
			"--units": unit_names = Array(v.split(","))
			"--states": states = Array(v.split(","))
			"--views": views = Array(v.split(","))
			"--cell": cell = _vec2i(v)
			"--cols": cols = int(v)
			"--samples": samples = int(v)
			"--step": step = int(v)
			"--id": instance_id = int(v)
			"--zoom": zoom = float(v)
			"--center":
				var p := v.split(",")
				center_override = Vector3(float(p[0]), float(p[1]), float(p[2]))
			"--radius": radius_override = float(v)
			"--style": style_override = int(v)
			"--team": team_override = int(v)
			"--dummy": dummy_at = float(v)
			"--poses":
				poses = []
				for s in v.split(","): poses.append(int(s))
			"--blood": blood = float(v)
			"--size": crowd_size = _vec2i(v)
			"--dist": crowd_dist = float(v)
			"--yaw": crowd_yaw = float(v)
			"--count": crowd_count = _vec2i(v)
			"--frames": frames = int(v)
			"--tag": tag = v
			"--serve": pass
			_: _say("WARNING: unknown argument " + a)


func _vec2i(v: String) -> Vector2i:
	var p := v.split("x")
	return Vector2i(int(p[0]), int(p[1]))


# ---------------------------------------------------------------- the world

func _build_world() -> void:
	_world = Node3D.new()
	root.add_child(_world)

	# The same sun, sky and tonemapping as view/WorldLayer.cs.
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-46.0, -38.0, 0.0)
	sun.light_energy = 1.35
	sun.light_color = Color(1.0, 0.95, 0.85)
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 120.0
	_world.add_child(sun)

	var sky := ProceduralSkyMaterial.new()
	sky.sky_top_color = Color(0.20, 0.45, 0.80)
	sky.sky_horizon_color = Color(0.62, 0.80, 0.92)
	sky.ground_bottom_color = Color(0.20, 0.30, 0.16)
	sky.ground_horizon_color = Color(0.62, 0.80, 0.92)
	var env := Environment.new()
	env.background_mode = Environment.BG_SKY
	env.sky = Sky.new()
	env.sky.sky_material = sky
	env.ambient_light_source = Environment.AMBIENT_SOURCE_SKY
	env.ambient_light_energy = 0.95
	env.tonemap_mode = Environment.TONE_MAPPER_FILMIC
	var we := WorldEnvironment.new()
	we.environment = env
	_world.add_child(we)

	var ground := MeshInstance3D.new()
	var plane := PlaneMesh.new()
	plane.size = Vector2(600.0, 600.0)
	ground.mesh = plane
	var gm := StandardMaterial3D.new()
	gm.albedo_color = Color(0.30, 0.40, 0.20)
	gm.roughness = 1.0
	ground.material_override = gm
	_world.add_child(ground)


func _load_mesh(path: String) -> Mesh:
	var packed: PackedScene = load(path)
	if packed == null:
		return null
	var node := packed.instantiate()
	var found := _first_mesh(node)
	node.free()
	return found


func _first_mesh(node: Node) -> Mesh:
	if node is MeshInstance3D and node.mesh != null:
		return node.mesh
	for c in node.get_children():
		var m := _first_mesh(c)
		if m != null:
			return m
	return null


func _unit(name: String) -> Dictionary:
	for u in UNITS:
		if u["name"] == name:
			var d: Dictionary = u.duplicate()
			if style_override >= 0: d["style"] = style_override
			if team_override >= 0: d["team"] = team_override
			return d
	_say("ERROR: no unit called " + name)
	return {}


func _material(style: int, fallen: bool, paint: String = "", bones: String = "") -> ShaderMaterial:
	var m := ShaderMaterial.new()
	m.shader = _shader
	if bones != "" and not fallen:         # a model with real animation: SoldierLayer.Animate (the living only)
		m.set_shader_parameter("skinned", true)
		m.set_shader_parameter("bone_map", load(bones))
	if paint != "":         # a painted model: SoldierLayer.Paint
		m.set_shader_parameter("painted", true)
		m.set_shader_parameter("paint_map", load(paint))
	m.set_shader_parameter("idle_style", 0 if fallen else style)
	m.set_shader_parameter("blood_coded", true)
	m.set_shader_parameter("ragdoll", fallen)
	if fallen:
		m.set_shader_parameter("ragdoll_style", style)     # SoldierLayer: one material per model
	return m


func _multimesh(mesh: Mesh, count: int) -> MultiMesh:
	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.use_custom_data = true
	mm.mesh = mesh
	mm.instance_count = count
	mm.custom_aabb = AABB(Vector3(-200, -5, -200), Vector3(400, 30, 400))
	var hidden := Transform3D(Basis.from_scale(Vector3(0.0001, 0.0001, 0.0001)), Vector3(0, -500, 0))
	for i in count:
		mm.set_instance_transform(i, hidden)
		mm.set_instance_custom_data(i, Color(0.5, 0.5, 0.5, 63.0))
	return mm


# SoldierLayer.PackCustomA
# (run_blend: how far from idle to run, 0 to 1, for the units with real animation; left out, a mover is fully in his run)
func _pack(shade: float, selected: bool, moving: bool, hit: bool, variant: int, progress: float, run_blend: float = -1.0) -> float:
	var shade_q := clampi(int(shade * 63.0 + 0.5), 0, 63)
	var atk_q := clampi(int(progress * 63.0 + 0.5), 0, 63)
	if run_blend < 0.0: run_blend = 1.0 if moving else 0.0
	var flags := (1 if selected else 0) + (2 if moving else 0) + (4 if hit else 0) + variant * 8 + clampi(int(run_blend * 7.0 + 0.5), 0, 7) * 256
	return flags * 4096.0 + atk_q * 64.0 + shade_q


# SoldierLayer.Coded
func _coded(team: Color, red: float, green: float, pattern: int, a: float) -> Color:
	return Color(
		floorf(red * 15.0 + 0.5) + 0.25 + 0.5 * clampf(team.r, 0.0, 1.0),
		floorf(green * 15.0 + 0.5) + 0.25 + 0.5 * clampf(team.g, 0.0, 1.0),
		float(pattern & 15) + 0.25 + 0.5 * clampf(team.b, 0.0, 1.0),
		a)


# SoldierLayer.FallTransform
func _fall_transform(style: int, feet: Vector3, facing: Vector3, fall_dir: Vector3, tilt: float, twist: float, lift: float) -> Transform3D:
	var model := clampi(style - 1, 0, CORE_MIN.size() - 1)
	var core_min: Vector3 = CORE_MIN[model]
	var core_max: Vector3 = CORE_MAX[model]
	var standing := Basis(Vector3(facing.x, 0.0, facing.z), Vector3.UP, Vector3(-facing.z, 0.0, facing.x))
	var down := clampf(tilt / (PI * 0.5), 0.0, 1.0)
	var basis := Basis(Vector3.UP.cross(fall_dir).normalized(), tilt) * standing * Basis(Vector3.UP, twist * down * down)
	var lowest := 1e9
	for corner in 8:
		var c := Vector3(
			core_min.x if (corner & 1) == 0 else core_max.x,
			core_min.y if (corner & 2) == 0 else core_max.y,
			core_min.z if (corner & 4) == 0 else core_max.z)
		lowest = minf(lowest, (basis * c).y)
	return Transform3D(basis, feet + Vector3(0.0, 0.02 + lift * down - lowest, 0.0))


func _hash01(n: int) -> float:
	var x := sin(float(n) * 127.1 + 311.7) * 43758.5453
	return x - floorf(x)


# ---------------------------------------------------------------- contact sheets

func _make_viewports(names: Array, size: Vector2i) -> void:
	for k in _viewports.keys():
		_viewports[k]["vp"].queue_free()
	_viewports.clear()
	for n in names:
		if not VIEW_DIRS.has(n):
			_say("ERROR: no view called " + str(n) + " (have " + ", ".join(VIEW_DIRS.keys()) + ")")
			continue
		var vp := SubViewport.new()
		vp.size = size
		vp.render_target_update_mode = SubViewport.UPDATE_ALWAYS
		vp.msaa_3d = Viewport.MSAA_4X
		root.add_child(vp)
		var cam := Camera3D.new()
		cam.fov = 30.0
		cam.near = 0.1
		cam.far = 2000.0
		vp.add_child(cam)
		cam.current = true
		var label := Label.new()
		label.position = Vector2(4, 2)
		label.add_theme_font_size_override("font_size", 13)
		label.add_theme_color_override("font_color", Color(1, 1, 1))
		label.add_theme_color_override("font_outline_color", Color(0, 0, 0))
		label.add_theme_constant_override("outline_size", 4)
		vp.add_child(label)
		_viewports[n] = {"vp": vp, "cam": cam, "label": label}


func _aim(names: Array, center: Vector3, radius: float) -> void:
	for n in names:
		var cam: Camera3D = _viewports[n]["cam"]
		var vp: SubViewport = _viewports[n]["vp"]
		var aspect := float(vp.size.x) / float(vp.size.y)
		var vfov := deg_to_rad(cam.fov)
		var hfov := 2.0 * atan(tan(vfov * 0.5) * aspect)
		var dist := radius / sin(minf(vfov, hfov) * 0.5) / zoom
		var dir: Vector3 = VIEW_DIRS[n].normalized()
		cam.position = center + dir * dist
		var up := Vector3(1, 0, 0) if absf(dir.y) > 0.99 else Vector3.UP
		cam.look_at(center, up)


func _grab(names: Array, text: String) -> Dictionary:
	for n in names:
		_viewports[n]["label"].text = n + "  " + text
	await RenderingServer.frame_post_draw
	await RenderingServer.frame_post_draw
	var out := {}
	for n in names:
		var img: Image = _viewports[n]["vp"].get_texture().get_image()
		img.convert(Image.FORMAT_RGBA8)
		out[n] = img
	return out


func _wait_frames(n: int) -> void:
	for i in n:
		await process_frame


func _run_sheets() -> void:
	if views.is_empty():
		views = ["side", "front", "game"]
	if states.is_empty():
		states = ["idle", "run", "atk1", "atk2", "hit", "fall", "fallen"]
	_make_viewports(views, cell)
	views = _viewports.keys()
	if views.is_empty():
		return

	for uname in unit_names:
		var u := _unit(uname)
		if u.is_empty():
			continue
		var mesh := _load_mesh(u["path"])
		if mesh == null:
			_say("ERROR: no mesh in " + str(u["path"]))
			continue
		var aabb := mesh.get_aabb()
		_say("%s: style %d, model bounds %s to %s" % [uname, int(u["style"]), str(aabb.position), str(aabb.end)])

		var living := MultiMeshInstance3D.new()
		living.multimesh = _multimesh(mesh, instance_id + 2)
		living.material_override = _material(u["style"], false, u.get("paint", ""), u.get("bones", ""))
		_world.add_child(living)
		var fallen := MultiMeshInstance3D.new()
		fallen.multimesh = _multimesh(mesh, 64)
		fallen.material_override = _material(u["style"], true, u.get("paint", ""))
		_world.add_child(fallen)

		for st in states:
			if st == "atk2" and int(u["style"]) >= 4 and int(u["style"]) != 10:
				continue        # archers, riders and shamans have one attack
			await _sheet(u, st, mesh, living.multimesh, fallen.multimesh)

		living.queue_free()
		fallen.queue_free()
		await process_frame


func _hide_all(mm: MultiMesh) -> void:
	var hidden := Transform3D(Basis.from_scale(Vector3(0.0001, 0.0001, 0.0001)), Vector3(0, -500, 0))
	for i in mm.instance_count:
		mm.set_instance_transform(i, hidden)


func _sheet(u: Dictionary, st: String, mesh: Mesh, living: MultiMesh, fallen: MultiMesh) -> void:
	var aabb := mesh.get_aabb()
	var team: Color = TEAM_COLORS[int(u["team"])]
	var green_blood: bool = (int(u["style"]) - 1) % 3 == 1
	var b_red := 0.0 if green_blood else blood
	var b_green := blood if green_blood else 0.0
	_hide_all(living)
	_hide_all(fallen)

	# What to frame: the whole model with room for it to move.
	var center := aabb.get_center()
	var radius := aabb.size.length() * 0.5 * 1.12
	var is_fall := st == "fall" or st == "fall_fwd" or st == "fallen"
	var mounted: bool = int(u["style"]) >= 7 and int(u["style"]) <= 9
	if is_fall:
		var away := 1.0 if st == "fall_fwd" else -1.0
		center = Vector3(away * aabb.size.y * 0.40, aabb.size.y * 0.30, 0.0)
		radius = aabb.size.y * 0.78 + aabb.size.x * 0.25
		if mounted:
			center = Vector3(0.0, aabb.size.y * 0.25, -away * aabb.size.y * 0.40)
			radius = aabb.size.length() * 0.62
	if dummy_at > 0.0 and not is_fall:
		center.x = (aabb.position.x + dummy_at - aabb.position.x) * 0.5
		radius = (dummy_at + aabb.size.x) * 0.5 * 1.1
		# A second soldier standing where an enemy in contact would stand, facing back.
		living.set_instance_transform(0, Transform3D(Basis(Vector3.UP, PI), Vector3(dummy_at, 0, 0)))
		living.set_instance_custom_data(0, _coded(TEAM_COLORS[3], 0, 0, 3, _pack(1.0, false, false, false, 0, 0.0)))
	if center_override != null:
		center = center_override
	if radius_override > 0.0:
		radius = radius_override
	_aim(views, center, radius)

	var n := samples
	var gap := step
	var labels: Array = []
	var bands_per_view := 1
	var cells: Array = []       # one Dictionary (view -> Image) per column

	if st == "idle" or st == "run":
		if n < 0: n = 16
		if gap < 0: gap = 18 if st == "idle" else 1
		living.set_instance_transform(instance_id, Transform3D.IDENTITY)
		living.set_instance_custom_data(instance_id, _coded(team, b_red, b_green, instance_id, _pack(1.0, false, st == "run", false, 0, 0.0)))
		var t0 := _frame
		for i in n:
			if i > 0:
				await _wait_frames(gap)
			var t := float(_frame - t0) / 60.0
			cells.append(await _grab(views, "%s %s  +%.2fs" % [u["name"], st, t]))
	elif st == "start" or st == "runatk":
		# The changes between clips, for the units with real animation: "start" goes from
		# standing to running a step of the blend at a time; "runatk" is the first attack
		# begun at a run (as when a charge reaches the enemy).
		if n < 0: n = 8
		living.set_instance_transform(instance_id, Transform3D.IDENTITY)
		for i in n:
			var part := float(i) / float(n - 1)
			var a := _pack(1.0, false, part > 0.5, false, 0, 0.0, part)
			if st == "runatk": a = _pack(1.0, false, true, false, 1, part * 0.3, 1.0)
			living.set_instance_custom_data(instance_id, _coded(team, b_red, b_green, instance_id, a))
			cells.append(await _grab(views, "%s %s  %.2f" % [u["name"], st, part if st == "start" else part * 0.3]))
	elif st == "atk1" or st == "atk2":
		if n < 0: n = 16
		var variant := 1 if st == "atk1" else 2
		living.set_instance_transform(instance_id, Transform3D.IDENTITY)
		for i in n:
			var prog := float(i) / float(n - 1) * 0.99
			living.set_instance_custom_data(instance_id, _coded(team, b_red, b_green, instance_id, _pack(1.0, false, false, false, variant, prog)))
			cells.append(await _grab(views, "%s %s  t=%.2f (%.2fs)" % [u["name"], st, prog, prog * float(u["dur"])]))
	elif st == "hit":
		var mid := 0.30
		var variants := [
			["idle", _pack(1.0, false, false, false, 0, 0.0)],
			["idle+hit", _pack(1.0, false, false, true, 0, 0.0)],
			["run", _pack(1.0, false, true, false, 0, 0.0)],
			["run+hit", _pack(1.0, false, true, true, 0, 0.0)],
			["atk1 t=.3", _pack(1.0, false, false, false, 1, mid)],
			["atk1+hit", _pack(1.0, false, false, true, 1, mid)],
			["selected", _pack(1.0, true, false, false, 0, 0.0)],
			["half health", _pack(0.75, false, false, false, 0, 0.0)],
		]
		living.set_instance_transform(instance_id, Transform3D.IDENTITY)
		for v in variants:
			living.set_instance_custom_data(instance_id, _coded(team, b_red, b_green, instance_id, v[1]))
			cells.append(await _grab(views, "%s %s" % [u["name"], v[0]]))
	elif st == "fall" or st == "fall_fwd":
		# The body going over, as SoldierLayer.StepFalls drives it: limp = sqrt(tilt / flat).
		if n < 0: n = cols
		bands_per_view = poses.size()
		var fall_dir := Vector3(1, 0, 0) if st == "fall_fwd" else Vector3(-1, 0, 0)
		if mounted:
			fall_dir = Vector3(0, 0, -1) if st == "fall_fwd" else Vector3(0, 0, 1)     # onto a flank, as SoldierLayer does
		for p in poses.size():
			var pose: int = poses[p]
			var twist := 0.0 if mounted else lerpf(-0.45, 0.45, _hash01(pose))
			for i in n:
				var k := float(i) / float(n - 1)
				var tilt := k * PI * 0.5
				var limp := sqrt(k)
				fallen.set_instance_transform(0, _fall_transform(int(u["style"]), Vector3.ZERO, Vector3(1, 0, 0), fall_dir, tilt, twist, 0.0))
				fallen.set_instance_custom_data(0, _coded(team, b_red, b_green, 5, _pack(lerpf(0.52, 0.40, limp), false, false, false, pose, limp)))
				cells.append(await _grab(views, "%s %s pose %d  tilt %d" % [u["name"], st, pose, int(rad_to_deg(tilt))]))
		n = n * poses.size()
	elif st == "fallen":
		# At rest, sixteen different poses, alternately on the back and on the front.
		if n < 0: n = 16
		for i in n:
			var pose := (i * 37 + 11) % 256
			var fall_dir := Vector3(1, 0, 0) if i % 4 == 3 else Vector3(-1, 0, 0)
			var twist := lerpf(-0.45, 0.45, _hash01(pose))
			var c2 := Vector3((1.0 if i % 4 == 3 else -1.0) * aabb.size.y * 0.40, aabb.size.y * 0.30, 0.0)
			if mounted:
				fall_dir = Vector3(0, 0, -1) if i % 2 == 1 else Vector3(0, 0, 1)
				twist = 0.0
				c2 = Vector3(0.0, aabb.size.y * 0.25, (-1.0 if i % 2 == 1 else 1.0) * aabb.size.y * 0.40)
			if center_override == null:
				_aim(views, c2, radius)
			fallen.set_instance_transform(0, _fall_transform(int(u["style"]), Vector3.ZERO, Vector3(1, 0, 0), fall_dir, PI * 0.5, twist, 0.0))
			fallen.set_instance_custom_data(0, _coded(team, b_red, b_green, 5, _pack(0.40, false, false, false, pose, 1.0)))
			cells.append(await _grab(views, "%s fallen pose %d %s" % [u["name"], pose, "(fwd)" if i % 4 == 3 else ""]))
	else:
		_say("ERROR: unknown state " + st)
		return

	# Lay the cells out: for each view, the columns in order, wrapped at `cols`.
	var bands := int(ceil(float(cells.size()) / float(cols)))
	var sheet := Image.create(cols * cell.x, bands * views.size() * cell.y, false, Image.FORMAT_RGBA8)
	sheet.fill(Color(0.08, 0.08, 0.08))
	for vi in views.size():
		for ci in cells.size():
			var img: Image = cells[ci][views[vi]]
			var at := Vector2i((ci % cols) * cell.x, (vi * bands + ci / cols) * cell.y)
			sheet.blit_rect(img, Rect2i(Vector2i.ZERO, cell), at)
	var file := "%s/%s_%s%s.png" % [out_dir, u["name"], st, ("_" + tag) if tag != "" else ""]
	sheet.save_png(file)
	_say("Saved %s  (%dx%d, %d cells, rows: %s)" % [file, sheet.get_width(), sheet.get_height(), cells.size(), ", ".join(views)])


# ---------------------------------------------------------------- a crowd, at the game's camera

func _run_crowd() -> void:
	if states.is_empty():
		states = ["idle", "run", "attack"]
	var vp := SubViewport.new()
	vp.size = crowd_size
	vp.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	vp.msaa_3d = Viewport.MSAA_4X
	root.add_child(vp)
	var cam := Camera3D.new()
	cam.fov = 50.0
	cam.near = 0.5
	cam.far = 3000.0
	vp.add_child(cam)
	cam.current = true
	var label := Label.new()
	label.position = Vector2(8, 4)
	label.add_theme_font_size_override("font_size", 16)
	label.add_theme_color_override("font_outline_color", Color(0, 0, 0))
	label.add_theme_constant_override("outline_size", 5)
	vp.add_child(label)

	# view/CameraRig.cs: pitch goes from 30 degrees at distance 7 to 66 at 520.
	var k := inverse_lerp(log(7.0), log(520.0), log(crowd_dist))
	var pitch := deg_to_rad(lerpf(30.0, 66.0, clampf(k, 0.0, 1.0)))
	var yaw := deg_to_rad(crowd_yaw)
	var back := Vector3(sin(yaw), 0.0, cos(yaw))
	cam.position = (back * cos(pitch) + Vector3.UP * sin(pitch)) * crowd_dist
	cam.look_at(Vector3.ZERO, Vector3.UP)

	for uname in unit_names:
		var u := _unit(uname)
		if u.is_empty():
			continue
		var mesh := _load_mesh(u["path"])
		if mesh == null:
			_say("ERROR: no mesh in " + str(u["path"]))
			continue
		var count := crowd_count.x * crowd_count.y
		var mmi := MultiMeshInstance3D.new()
		var mm := _multimesh(mesh, count)
		mmi.multimesh = mm
		mmi.material_override = _material(u["style"], false, u.get("paint", ""), u.get("bones", ""))
		_world.add_child(mmi)
		var team: Color = TEAM_COLORS[int(u["team"])]

		# A loose block one slot spacing apart (data/sim.json slotSpacing 1.0), facing +x, a little ragged.
		for i in count:
			var gx := i % crowd_count.x
			var gz := i / crowd_count.x
			var jitter := Vector3(_hash01(i * 3 + 1) - 0.5, 0.0, _hash01(i * 3 + 2) - 0.5) * 0.35
			var pos := Vector3((gx - (crowd_count.x - 1) * 0.5) * 1.0, 0.0, (gz - (crowd_count.y - 1) * 0.5) * 1.0) + jitter
			var turn := (_hash01(i * 7 + 5) - 0.5) * 0.5
			mm.set_instance_transform(i, Transform3D(Basis(Vector3.UP, turn), pos))

		for st in states:
			var cycle := float(u["cd"]) / 20.0
			var dur: float = u["dur"]
			var t0 := _frame
			for f in frames:
				if f > 0:
					await _wait_frames(step if step > 0 else 6)
				var t := float(_frame - t0) / 60.0
				for i in count:
					var a := _pack(1.0, false, st == "run", false, 0, 0.0)
					if st == "attack":
						# Swings at the unit's real cadence: one every cooldownTicks, each lasting its attack duration.
						var tt := t + _hash01(i * 13 + 3) * cycle
						var local := fmod(tt, cycle)
						if local < dur:
							var variant := 1 + ((int(tt / cycle) + i) & 1)
							a = _pack(1.0, false, false, false, variant, local / dur)
					mm.set_instance_custom_data(i, _coded(team, blood, 0.0, i, a))
				label.text = "%s  %s  +%.2fs   camera distance %d, pitch %d" % [u["name"], st, t, int(crowd_dist), int(rad_to_deg(pitch))]
				await RenderingServer.frame_post_draw
				await RenderingServer.frame_post_draw
				var img := vp.get_texture().get_image()
				var file := "%s/crowd_%s_%s_d%d%s_f%d.png" % [out_dir, u["name"], st, int(crowd_dist), ("_" + tag) if tag != "" else "", f]
				img.save_png(file)
				_say("Saved " + file)
		mmi.queue_free()
		await process_frame
	vp.queue_free()
