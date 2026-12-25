extends SceneTree
## Compares shader sources on real graphics hardware in one frozen Flight 15 scene.
## Both versions run in the same process and camera, alternating, so neither scene state nor
## temperature drift separates them. Software renderers are refused.
##
##   EXOSPHERE_AB_DIR=/path/with/other/versions "$GODOT_BIN" --path . --display-driver x11 \
##     --rendering-method forward_plus --rendering-driver vulkan --resolution 1920x1080 \
##     --script tools/perf/shader_ab_probe.gd
##
## EXOSPHERE_AB_DIR holds files named as in assets/shaders; those are the "a" arm and the working
## tree is "b". EXOSPHERE_AB_VIEW is catch (default) or ascent, EXOSPHERE_AB_MET the mission time of
## the ascent view (default 10 s), EXOSPHERE_AB_ROUNDS the number of alternations and
## EXOSPHERE_AB_CAPTURE an existing directory for one image of each arm. Run nothing else meanwhile.

const SHADERS := "res://assets/shaders/"
const WARMUP := 30
const SAMPLES := 90
var viewport: RID

func _initialize() -> void:
	call_deferred("run")

func _choose(node: Node, prefixes: Array) -> bool:
	if node is Button:
		for prefix in prefixes:
			if node.text.begins_with(prefix):
				node.pressed.emit()
				return true
	for child in node.get_children():
		if _choose(child, prefixes): return true
	return false

func _fail(message: String) -> void:
	printerr("SHADER_AB_FAIL " + message)
	quit(1)

func run() -> void:
	print("SHADER_AB adapter=%s driver=%s method=%s" % [RenderingServer.get_video_adapter_name(),
		RenderingServer.get_current_rendering_driver_name(), RenderingServer.get_current_rendering_method()])
	if RenderingServer.get_video_adapter_type() not in [RenderingDevice.DEVICE_TYPE_INTEGRATED_GPU, RenderingDevice.DEVICE_TYPE_DISCRETE_GPU]:
		_fail("no graphics hardware"); return
	var directory := OS.get_environment("EXOSPHERE_AB_DIR")
	var arms := {"a": {}, "b": {}}
	for file in DirAccess.get_files_at(directory):
		if not ResourceLoader.exists(SHADERS + file): _fail("unknown shader " + file); return
		arms["a"][file] = FileAccess.get_file_as_string(directory.path_join(file))
		arms["b"][file] = FileAccess.get_file_as_string(SHADERS + file)
	if arms["a"].is_empty(): _fail("EXOSPHERE_AB_DIR has no shaders"); return

	var menu := (load("res://scenes/ui/MainMenu.tscn") as PackedScene).instantiate()
	root.add_child(menu)
	current_scene = menu
	await process_frame
	if not _choose(menu, ["EXPLORE FLIGHT 15", "EXPLORAR VUELO 15"]): _fail("no Flight 15 button"); return
	await process_frame
	var catch_view := OS.get_environment("EXOSPHERE_AB_VIEW") != "ascent"
	if not _choose(menu, ["FLY THE ENTRY", "VOLAR EL CAPÍTULO"] if catch_view else ["START ASCENT", "INICIAR ASCENSO"]):
		_fail("no chapter button"); return
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	var ready := false
	if catch_view: ready = await _reach_catch()
	else: ready = await _reach_ascent()
	if not ready: return
	paused = true

	viewport = root.get_viewport_rid()
	RenderingServer.viewport_set_measure_render_time(viewport, true)
	var rounds := int(OS.get_environment("EXOSPHERE_AB_ROUNDS")) if OS.has_environment("EXOSPHERE_AB_ROUNDS") else 6
	var times := {"a": [], "b": []}
	var frames := {"a": [], "b": []}
	for turn in range(rounds):
		# a b, b a, a b: neither arm always follows the other.
		for arm in (["a", "b"] if turn % 2 == 0 else ["b", "a"]):
			_apply(arms[arm])
			var before := Time.get_ticks_usec()
			await RenderingServer.frame_post_draw
			await RenderingServer.frame_post_draw
			print("SHADER_AB_SWITCH round=%d arm=%s two_frames_ms=%.1f" % [turn, arm, (Time.get_ticks_usec() - before) / 1000.0])
			for i in range(WARMUP): await RenderingServer.frame_post_draw
			var last := Time.get_ticks_usec()
			for i in range(SAMPLES):
				await RenderingServer.frame_post_draw
				var now := Time.get_ticks_usec()
				frames[arm].append((now - last) / 1000.0)
				last = now
				times[arm].append(RenderingServer.viewport_get_measured_render_time_gpu(viewport))
			if turn == 0:
				print("SHADER_AB_SCENE arm=%s draw_calls=%d primitives=%d" % [arm,
					RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_DRAW_CALLS_IN_FRAME),
					RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_PRIMITIVES_IN_FRAME)])
				var output := OS.get_environment("EXOSPHERE_AB_CAPTURE")
				if not output.is_empty() and root.get_texture().get_image().save_png(output.path_join("arm_%s.png" % arm)) != OK:
					_fail("capture failed"); return
	for arm in ["a", "b"]:
		print("SHADER_AB_RESULT arm=%s samples=%d gpu_ms %s frame_ms %s" % [arm, times[arm].size(),
			_percentiles(times[arm]), _percentiles(frames[arm])])
	print("SHADER_AB_OK")
	quit()

func _apply(sources: Dictionary) -> void:
	for file in sources:
		var resource := load(SHADERS + file)
		resource.code = sources[file]

func _percentiles(values: Array) -> String:
	var sorted := values.duplicate()
	sorted.sort()
	var at := func(p: float) -> float: return sorted[mini(sorted.size() - 1, int(p * sorted.size()))]
	return "p50=%.2f p95=%.2f p99=%.2f" % [at.call(0.50), at.call(0.95), at.call(0.99)]

func _reach_catch() -> bool:
	# The descent is not the subject: leave the 3D scene out. Do not stop the render loop instead:
	# Vulkan then stalls on the uploads that no frame retires, and the descent takes over half an hour.
	root.disable_3d = true
	for _frame in range(10): await process_frame
	var mission := root.find_child("MissionManager", true, false)
	if mission == null: _fail("no MissionManager"); return false
	var phases: Array[String] = []
	mission.connect("PhaseChanged", func(phase: String): phases.append(phase))
	for _frame in range(54_000):
		await process_frame
		if phases.has("CAUGHT"):
			root.disable_3d = false
			for i in range(60): await RenderingServer.frame_post_draw
			return true
		if phases.has("LANDED") or phases.has("CRASHED"): break
	_fail("the ship was not caught")
	return false

func _reach_ascent() -> bool:
	var target := float(OS.get_environment("EXOSPHERE_AB_MET")) if OS.has_environment("EXOSPHERE_AB_MET") else 10.0
	root.disable_3d = true
	for _frame in range(2000 + int(target * 120.0)):
		await process_frame
		var bridge := root.find_child("SimulationBridge", true, false)
		if bridge == null: continue
		var state: Dictionary = bridge.call("GetFlight14ExplorationSnapshot")
		if not state.is_empty() and float(state["met"]) >= target:
			root.disable_3d = false
			for i in range(60): await RenderingServer.frame_post_draw
			return true
	_fail("the ascent did not reach T+%d s" % int(target))
	return false
