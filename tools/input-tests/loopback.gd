extends SceneTree

var game
var bar
var service
var players

func _initialize():
    run.call_deferred()

func timeout():
    printerr("Timeout ", game.get_node("HUD/Panel/Stats").text)
    quit(1)

func run():
    var args = OS.get_cmdline_user_args()
    var host = args[0] == "host"
    var mode = int(args[1])
    game = load("res://InputSyncKit/Game.tscn").instantiate()
    root.add_child(game)
    service = game.get_node("InputService")
    players = game.get_node("Players")
    bar = game.get_node("HUD/Panel/Bar")
    service.Port = 17020 + mode
    service.Delivery = mode if host or mode == 2 else 0
    create_timer(14).timeout.connect(timeout)
    if host:
        bar.get_node("Host").pressed.emit()
        print("LISTEN")
    for cycle in 2:
        if not host:
            bar.get_node("Join").pressed.emit()
        while players.get_child_count() != 2:
            await process_frame
        var guest = players.get_child(1)
        if guest.name == "Peer1":
            guest = players.get_child(0)
        if host:
            while guest.position.x < 370:
                await process_frame
            bar.get_node("Move").pressed.emit()
            while players.get_child_count() != 1:
                await process_frame
        else:
            if service.Negotiated != mode:
                quit(1)
                return
            var start = guest.position.x
            Input.action_press("MoveRight")
            await physics_frame
            await physics_frame
            await process_frame
            if guest.position.x <= start:
                quit(1)
                return
            while guest.position.x < 390:
                await process_frame
            Input.action_release("MoveRight")
            while service.Ack < 10 or service.Corrections < 1 or guest.position.x < 500:
                await process_frame
            print(game.get_node("HUD/Panel/Stats").text)
            bar.get_node("Leave").pressed.emit()
            while players.get_child_count() != 0:
                await process_frame
            await create_timer(0.35).timeout
    print("PASS ", args)
    quit()
