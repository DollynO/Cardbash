# Run with Godot .NET --path . --script tools/playtest/item_browser_test.gd
extends SceneTree

var menus = {}
var grid
var clear
var names = {}

func _initialize():
    run.call_deferred()

func select_filter(group, value):
    var menu = menus[group]
    for index in menu.item_count:
        if menu.get_item_text(index) == value:
            menu.index_pressed.emit(index)
            return
    fail("Missing %s / %s" % [group, value])

func fail(message):
    push_error(message)
    quit(1)

func results():
    return grid.get_children().filter(func(node): return node.visible).map(func(node): return names[str(node.name)])

func check_card_text():
    for node in grid.get_children():
        var desc = node.get_node("Description")
        if desc.get_content_height() > desc.size.y:
            fail("Clipped description for " + names[str(node.name)])
            return false
    return true

func run():
    var scene = load("res://Scenes/DeckBuilder.tscn").instantiate()
    root.add_child(scene)
    await process_frame
    var items = scene.find_child("Items", true, false)
    items.get_parent().current_tab = items.get_index()
    grid = items.find_child("ItemCardContainer", true, false)
    var entries = JSON.parse_string(FileAccess.get_file_as_string("res://Config/card_base_config.json")).items
    for id in entries:
        names[id] = entries[id].displayName
    for button in items.find_children("*", "MenuButton", true, false):
        menus[button.text] = button.get_popup()
    for button in items.find_children("*", "Button", true, false):
        if button.text == "Clear all":
            clear = button
    select_filter("Attack type", "Melee")
    select_filter("Trigger", "On Hit")
    if not results().has("Relentless"): return fail("Missing Relentless")
    clear.pressed.emit()
    select_filter("Attack type", "Projectile")
    select_filter("Stat increases", "Durability")
    if not results().has("Railgun") or not results().has("Reinforced Bullets"): return fail("Missing durability cards")
    clear.pressed.emit()
    select_filter("Trigger", "On Projectile Destroyed")
    if not results().has("Rage"): return fail("Missing Rage")
    select_filter("Trigger", "On Deflection")
    if not results().has("Rage") or not results().has("Deflection"): return fail("Expected union")
    select_filter("Trigger", "On Projectile Destroyed")
    if results().has("Rage"): return fail("Unexpected Rage")
    clear.pressed.emit()
    select_filter("From", "Fire")
    select_filter("To", "Ice")
    if results() != ["Fire frost converter"]: return fail("Wrong conversion")
    clear.pressed.emit()
    if results().size() != entries.size(): return fail("Clear all")
    var group = items.find_children("*", "OptionButton", true, false)[0]
    for index in group.item_count:
        group.select(index)
        group.item_selected.emit(index)
        await process_frame
    clear.pressed.emit()
    await process_frame
    if not check_card_text(): return
    var search = items.find_child("Search", true, false)
    search.text = "crit dagger"
    search.text_changed.emit(search.text)
    if results() != ["Crit Dagger"]: return fail("Item name search")
    var abilities = scene.find_child("Abilities", true, false)
    items.get_parent().current_tab = abilities.get_index()
    grid = abilities.find_child("AbilityCardContainer", true, false)
    entries = JSON.parse_string(FileAccess.get_file_as_string("res://Config/card_base_config.json")).abilities
    for id in entries:
        names[id] = entries[id].displayName
    for button in abilities.find_children("*", "MenuButton", true, false):
        menus[button.text] = button.get_popup()
    for button in abilities.find_children("*", "Button", true, false):
        if button.text == "Clear all":
            clear = button
    select_filter("Element", "Physical")
    select_filter("Category", "Melee")
    if results() != ["Flicker"]: return fail("Ability filters")
    search = abilities.find_child("Search", true, false)
    search.text = "frost"
    search.text_changed.emit(search.text)
    if not results().is_empty(): return fail("Expected empty results")
    clear.pressed.emit()
    if results().size() != entries.size(): return fail("Clear ability filters")
    search.text = "ice"
    search.text_changed.emit(search.text)
    if not results().has("Ice Arrow"): return fail("Ability search")
    clear.pressed.emit()
    await create_timer(.5).timeout
    if not check_card_text(): return
    # Exercise a new in-memory deck without saving to disk.
    scene.find_child("NewDeck", true, false).pressed.emit()
    var rows = scene.find_child("SelectedDeckCardsContainer", true, false)
    var click = InputEventMouseButton.new()
    click.button_index = MOUSE_BUTTON_LEFT
    click.pressed = true
    grid.get_child(0)._gui_input(click)
    if rows.get_child_count() != 1: return fail("Add ability to a new deck")
    for value in [2, 3, 4, 3, 2, 1, 0]:
        var row = rows.get_child(0)
        var controls = row.find_children("*", "Button", false, false)
        var count = row.find_children("*", "Label", false, false)[1]
        controls[1 if int(count.text) < value else 0].pressed.emit()
        await process_frame
        if value == 0:
            if rows.get_child_count() != 0: return fail("Remove last copy")
            break
        row = rows.get_child(0)
        if int(row.find_children("*", "Label", false, false)[1].text) != value: return fail("Copy count")
        if row.find_children("*", "Button", false, false)[1].disabled != (value >= 4): return fail("Copy limit")
        if row.size.x > rows.get_parent().size.x: return fail("Deck width")
    print("PASS ability and item search, filters, groups, clear all and deck editing")
    scene.queue_free()
    await process_frame
    quit()
