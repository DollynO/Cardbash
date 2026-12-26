extends SceneTree

func inventory(path: String):
    var dir = DirAccess.open(path)
    dir.include_hidden = true
    for name in dir.get_files():
        print("PACK ", path.path_join(name))
    for child in dir.get_directories():
        inventory(path.path_join(child))

func _initialize():
    if not ProjectSettings.load_resource_pack(OS.get_cmdline_user_args()[0]):
        quit(1)
        return
    inventory("res://")
    quit()
