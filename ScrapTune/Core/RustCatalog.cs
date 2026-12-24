namespace ScrapTune.Core;

public sealed record Cvar(string Name, string Value);

public sealed record RustTweak(string Id, string Group, string Title, string Description, Cvar[] Changes)
{
    /// <summary>Applied when every variable that exists in client.cfg already has the tweak's value.</summary>
    public bool? State(ClientCfg cfg)
    {
        var present = Changes.Where(c => cfg.Has(c.Name)).ToList();
        if (present.Count == 0) return null;
        int matched = present.Count(c => ClientCfg.Same(cfg.Get(c.Name), c.Value));
        if (matched == present.Count) return true;
        return matched == 0 ? false : null;
    }
}

public static class RustTweaks
{
    public static readonly string Recommended = Loc.T("Рекомендуемые", "Recommended");
    public static readonly string Visual = Loc.T("Визуальные эффекты", "Visual effects");
    public static readonly string Interface = Loc.T("Интерфейс", "Interface");
    public static readonly string Experimental = Loc.T("Экспериментальные", "Experimental");

    public static readonly string[] Groups = { Recommended, Visual, Interface, Experimental };

    public static readonly RustTweak[] All =
    {
        new("junk", Recommended, Loc.T("Убрать лишние эффекты", "Remove extra effects"),
            Loc.T("Выключает грязь на линзе, блум, размытие в движении, виньетку, лучи солнца, глубину резкости, красный экран при уроне, логотипы и игровые подсказки.", "Turns off lens dirt, bloom, motion blur, vignette, sun shafts, depth of field, the red damage screen, logos and game hints."),
            new Cvar[] { new("effects.lensdirt", "False"), new("effects.bloom", "False"), new("effects.motionblur", "False"),
                new("effects.vignet", "False"), new("effects.shafts", "False"), new("graphics.dof", "False"),
                new("effects.hurtoverlay", "False"), new("graphics.branding", "False"), new("gametip.showgametips", "False") }),
        new("legs", Recommended, Loc.T("Скрыть свои ноги", "Hide your own legs"),
            Loc.T("Ноги персонажа не видны от первого лица — проще целиться вниз.", "Your character's legs are not visible in first person, so aiming down is easier."),
            new Cvar[] { new("legs.enablelegs", "False") }),
        new("shake", Recommended, Loc.T("Меньше тряски камеры", "Less camera shake"),
            Loc.T("Ограничивает тряску экрана и убирает покачивание головы при беге и толчок камеры при получении урона.", "Limits screen shake and removes head bob when running and the camera kick when taking damage."),
            new Cvar[] { new("client.clampscreenshake", "True"), new("client.headbob", "False"), new("client.hurtpunch", "False") }),
        new("treemarker", Recommended, Loc.T("Контрастные крестики на деревьях", "High-contrast tree markers"),
            Loc.T("Меняет цвет отметки на дереве на более заметный (цвет №1 из настроек доступности).", "Makes the tree marker a more visible colour (colour #1 from the accessibility settings)."),
            new Cvar[] { new("accessibility.treemarkercolor", "1") }),
        new("occlusion", Recommended, Loc.T("Выключить безопасный режим отсечения", "Turn off safe occlusion mode"),
            Loc.T("Безопасный режим отсечения невидимых объектов сильно снижает FPS. Твик следит, чтобы он был выключен.", "Safe occlusion culling mode costs a lot of FPS. This tweak keeps it off."),
            new Cvar[] { new("culling.safemode", "False") }),

        new("gibs", Visual, Loc.T("Без обломков при разрушении", "No debris when destroyed"),
            Loc.T("Постройки и объекты разрушаются без разлетающихся обломков. Звук разрушения остаётся.", "Buildings and objects break without flying debris. The destruction sound stays."),
            new Cvar[] { new("effects.maxgibs", "0") }),
        new("footik", Visual, Loc.T("Без подстройки ног под рельеф", "No foot IK on terrain"),
            Loc.T("Возвращает простую анимацию ног, которая не подстраивается под неровности. Немного разгружает ПК.", "Brings back the simple leg animation that does not adapt to uneven ground. Slightly lighter on the PC."),
            new Cvar[] { new("player.footik", "False") }),
        new("strobe", Visual, Loc.T("Выключить стробоскопы", "Turn off strobe lights"),
            Loc.T("Стробоскопы не мигают, остаётся только звук. Сильно помогает FPS рядом с несколькими стробоскопами.", "Strobe lights do not flash; only the sound stays. Helps FPS a lot near several strobes."),
            new Cvar[] { new("strobelight.forceoff", "True") }),
        new("vmfov", Visual, Loc.T("Меньше предметы в руках", "Smaller items in hands"),
            Loc.T("Оружие и предметы в руках не растягиваются вместе с углом обзора. Заметно при FOV выше 70.", "Weapons and items in hands do not stretch with the field of view. Noticeable at FOV above 70."),
            new Cvar[] { new("graphics.vm_fov_scale", "False") }),
        new("mirrors", Visual, Loc.T("Без отражений в зеркалах и стёклах", "No reflections in mirrors and glass"),
            Loc.T("Отключает планарные отражения. На обычных серверах их почти нет, но на кастомных картах они съедают FPS.", "Turns off planar reflections. Regular servers barely have them, but on custom maps they eat FPS."),
            new Cvar[] { new("reflection.planarreflections", "False") }),

        new("eventtips", Interface, Loc.T("Подсказки о серверных ивентах", "Server event notices"),
            Loc.T("Показывать уведомления о карго, патрульном вертолёте, чинуке и других событиях.", "Show notices about cargo, the patrol helicopter, the Chinook and other events."),
            new Cvar[] { new("gametip.server_event_tips", "True") }),
        new("quickcraft", Interface, Loc.T("Без задержки в быстром крафте", "No delay in quick craft"),
            Loc.T("Убирает подтормаживание кнопок в меню быстрого крафта.", "Removes the button lag in the quick craft menu."),
            new Cvar[] { new("inventory.quickcraft_button_delay", "0") }),
        new("bags", Interface, Loc.T("Мгновенное удаление спальников", "Instant sleeping bag removal"),
            Loc.T("Спальник удаляется сразу после нажатия на крестик на карте, без ожидания.", "A sleeping bag is removed right after you click its cross on the map, with no wait."),
            new Cvar[] { new("client.bag_unclaim_duration", "0") }),
        new("mapinfo", Interface, Loc.T("Информация о карте в F8", "Map info in F8"),
            Loc.T("Добавляет тип, размер и сид карты в окно производительности (F8).", "Adds the map type, size and seed to the performance window (F8)."),
            new Cvar[] { new("debug.showworldinfoinperformancereadout", "True") }),
        new("errors", Interface, Loc.T("Скрыть красные ошибки", "Hide red errors"),
            Loc.T("Убирает всплывающие клиентские ошибки в углу экрана.", "Removes the client error pop-ups in the corner of the screen."),
            new Cvar[] { new("console.erroroverlay", "False") }),
        new("admingestures", Interface, Loc.T("Админские жесты в меню", "Admin gestures in the menu"),
            Loc.T("Показывает скрытые анимации в настройке жестов. Работают только с правами админа на сервере.", "Shows hidden animations in the gesture setup. They only work with admin rights on the server."),
            new Cvar[] { new("gesturecollection.showadmincinematicgesturesinbindings", "True") }),
        new("skinsort", Interface, Loc.T("Скины по дате использования", "Skins by last use"),
            Loc.T("В меню крафта сначала показываются недавно использованные скины.", "The craft menu shows recently used skins first."),
            new Cvar[] { new("client.sortskinsrecentlyused", "True") }),
        new("console", Interface, Loc.T("Крупная консоль", "Large console"),
            Loc.T("Увеличивает шрифт консоли F1.", "Makes the F1 console font bigger."),
            new Cvar[] { new("global.consolescale", "16") }),

        new("pickup", Experimental, Loc.T("Подбор предметов по отдельности", "Pick up items one by one"),
            Loc.T("Каждый подобранный предмет показывается отдельным уведомлением, как раньше.", "Each picked-up item shows as its own notice, like before."),
            new Cvar[] { new("global.usesingleitempickupnotice", "False") }),
        new("radial", Experimental, Loc.T("Быстрое радиальное меню", "Fast radial menu"),
            Loc.T("Радиальное меню открывается быстрее при удержании кнопки. Непривычно и не советуем при низком FPS.", "The radial menu opens faster when you hold the button. It feels unusual; not advised at low FPS."),
            new Cvar[] { new("input.holdtime", "0.1") }),
        new("lefthand", Experimental, Loc.T("Режим левой руки", "Left-hand mode"),
            Loc.T("Оружие и предметы отображаются в левой руке.", "Weapons and items are shown in the left hand."),
            new Cvar[] { new("graphics.vm_horizontal_flip", "True") }),
    };
}

/// <summary>Remembers the values a tweak replaced, so switching it off restores the user's own settings.</summary>
public static class RustTweakState
{
    static string FilePath => Path.Combine(AppPaths.Roaming, "rust-tweaks-previous.json");

    public static void Apply(ClientCfg cfg, RustTweak tweak, bool enable)
    {
        var saved = JsonStore.Load<Dictionary<string, Dictionary<string, string>>>(FilePath);
        if (enable)
        {
            var previous = new Dictionary<string, string>();
            foreach (var c in tweak.Changes)
            {
                if (cfg.Get(c.Name) is { } old) previous[c.Name] = old;
                if (cfg.Has(c.Name)) cfg.Set(c.Name, c.Value);
            }
            saved[tweak.Id] = previous;
        }
        else if (saved.TryGetValue(tweak.Id, out var previous))
        {
            foreach (var (name, value) in previous)
                if (cfg.Has(name)) cfg.Set(name, value);
            saved.Remove(tweak.Id);
        }
        else
        {
            foreach (var c in tweak.Changes)
                if (cfg.Has(c.Name) && Defaults.TryGetValue(c.Name, out var def)) cfg.Set(c.Name, def);
        }
        JsonStore.Save(FilePath, saved);
    }

    // Game defaults used when we have no record of the value a tweak replaced.
    static readonly Dictionary<string, string> Defaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["effects.lensdirt"] = "True", ["effects.bloom"] = "True", ["effects.vignet"] = "True", ["effects.shafts"] = "True",
        ["effects.hurtoverlay"] = "True", ["graphics.branding"] = "True", ["gametip.showgametips"] = "True",
        ["legs.enablelegs"] = "True", ["client.clampscreenshake"] = "False", ["client.headbob"] = "True", ["client.hurtpunch"] = "True",
        ["accessibility.treemarkercolor"] = "0", ["culling.safemode"] = "True", ["effects.maxgibs"] = "-1",
        ["player.footik"] = "True", ["strobelight.forceoff"] = "False", ["graphics.vm_fov_scale"] = "True",
        ["reflection.planarreflections"] = "True", ["gametip.server_event_tips"] = "False",
        ["inventory.quickcraft_button_delay"] = "0.5", ["client.bag_unclaim_duration"] = "2",
        ["debug.showworldinfoinperformancereadout"] = "False", ["console.erroroverlay"] = "True",
        ["gesturecollection.showadmincinematicgesturesinbindings"] = "False", ["client.sortskinsrecentlyused"] = "False",
        ["global.consolescale"] = "12", ["global.usesingleitempickupnotice"] = "True", ["input.holdtime"] = "0.2",
        ["graphics.vm_horizontal_flip"] = "False",
    };
}

public sealed record GraphicsLevel(string Name, Cvar[] Values);

public sealed record GraphicsOption(string Id, string Title, string Description, GraphicsLevel[] Levels)
{
    /// <summary>Index of the level matching client.cfg, or -1 for a custom combination.</summary>
    public int CurrentLevel(ClientCfg cfg)
    {
        for (int i = 0; i < Levels.Length; i++)
        {
            var present = Levels[i].Values.Where(v => cfg.Has(v.Name)).ToList();
            if (present.Count > 0 && present.All(v => ClientCfg.Same(cfg.Get(v.Name), v.Value))) return i;
        }
        return -1;
    }
}

public sealed record GraphicsPreset(string Name, string Description, Dictionary<string, int> Levels);

public static class GraphicsCatalog
{
    static GraphicsLevel L(string name, params (string, string)[] values) =>
        new(name, values.Select(v => new Cvar(v.Item1, v.Item2)).ToArray());

    public static readonly GraphicsOption[] Options =
    {
        new("shadows", Loc.T("Тени", "Shadows"), Loc.T("Качество теней и количество источников света, которые их отбрасывают. Самый тяжёлый для FPS параметр после дальности.", "Shadow quality and how many light sources cast them. The heaviest setting for FPS after draw distance."),
            new[] {
                L(Loc.T("Производительность", "Performance"), ("graphicssettings.shadowqualitypreset", "0"), ("graphics.shadowlights", "0")),
                L(Loc.T("Незаметные", "Subtle"), ("graphicssettings.shadowqualitypreset", "1"), ("graphics.shadowlights", "0")),
                L(Loc.T("Мягкие", "Soft"), ("graphicssettings.shadowqualitypreset", "2"), ("graphics.shadowlights", "1")),
                L(Loc.T("Чёткие", "Sharp"), ("graphicssettings.shadowqualitypreset", "3"), ("graphics.shadowlights", "2")),
            }),
        new("textures", Loc.T("Текстуры", "Textures"), Loc.T("Разрешение текстур предметов, построек, скал и скинов. Сильно нагружает видеопамять: при VRAM меньше 4 ГБ берите «Низкое» или «Картошка».", "Texture resolution for items, buildings, rocks and skins. Heavy on video memory: with less than 4 GB of VRAM pick “Low” or “Potato”."),
            new[] {
                L(Loc.T("Картошка", "Potato"), ("graphicssettings.globaltexturemipmaplimit", "3")),
                L(Loc.T("Низкое", "Low"), ("graphicssettings.globaltexturemipmaplimit", "2")),
                L(Loc.T("Среднее", "Medium"), ("graphicssettings.globaltexturemipmaplimit", "1")),
                L(Loc.T("Высокое", "High"), ("graphicssettings.globaltexturemipmaplimit", "0")),
            }),
        new("lighting", Loc.T("Освещение", "Lighting"), Loc.T("Контактные тени и затенение в экранном пространстве: насколько предметы рядом затеняют друг друга.", "Contact shadows and screen-space ambient occlusion: how much nearby objects shade each other."),
            new[] {
                L(Loc.T("Низкое", "Low"), ("graphics.contactshadows", "False"), ("sss.enabled", "False")),
                L(Loc.T("Среднее", "Medium"), ("graphics.contactshadows", "False"), ("sss.enabled", "True")),
                L(Loc.T("Высокое", "High"), ("graphics.contactshadows", "True"), ("sss.enabled", "True")),
            }),
        new("trees", Loc.T("Деревья", "Trees"), Loc.T("Сколько деревьев рисуется объёмными. На низком дальние деревья плоские.", "How many trees are drawn in 3D. On low, distant trees are flat."),
            new[] {
                L(Loc.T("Низкое", "Low"), ("tree.quality", "0"), ("tree.meshes", "50")),
                L(Loc.T("Среднее", "Medium"), ("tree.quality", "100"), ("tree.meshes", "100")),
                L(Loc.T("Высокое", "High"), ("tree.quality", "150"), ("tree.meshes", "150")),
                L(Loc.T("Максимум", "Maximum"), ("tree.quality", "200"), ("tree.meshes", "200")),
            }),
        new("water", Loc.T("Вода и отражения", "Water and reflections"), Loc.T("Качество воды и отражения на ней. Красиво, но мешает в PVP и снижает FPS.", "Water quality and its reflections. Pretty, but gets in the way in PvP and lowers FPS."),
            new[] {
                L(Loc.T("Выключены", "Off"), ("water.reflections", "0"), ("water.quality", "0")),
                L(Loc.T("Средние", "Medium"), ("water.reflections", "1"), ("water.quality", "1")),
                L(Loc.T("Высокие", "High"), ("water.reflections", "2"), ("water.quality", "2")),
            }),
        new("grass", Loc.T("Трава", "Grass"), Loc.T("Чем гуще и дальше трава, тем сложнее увидеть противника. На FPS влияет мало.", "The thicker and farther the grass, the harder it is to see an enemy. Little effect on FPS."),
            new[] {
                L(Loc.T("Комбат", "Combat"), ("grass.quality", "0"), ("grass.distance", "100")),
                L(Loc.T("Среднее", "Medium"), ("grass.quality", "50"), ("grass.distance", "150")),
                L(Loc.T("Высокое", "High"), ("grass.quality", "100"), ("grass.distance", "200")),
            }),
        new("clouds", Loc.T("Облака", "Clouds"), Loc.T("Объёмные облака. На минимуме немного лучше видимость в плохую погоду.", "Volumetric clouds. At minimum, visibility in bad weather is a bit better."),
            new[] {
                L(Loc.T("Минимум", "Minimum"), ("graphics.volumetric_clouds", "0")),
                L(Loc.T("Оптимально", "Optimal"), ("graphics.volumetric_clouds", "1")),
                L(Loc.T("Высокое", "High"), ("graphics.volumetric_clouds", "2")),
            }),
        new("aa", Loc.T("Сглаживание", "Anti-aliasing"), Loc.T("Без сглаживания края резкие (лучше видно в PVP), сильное — мягкая картинка для записи видео.", "Without anti-aliasing edges are sharp (easier to see in PvP); strong gives a soft picture for recording video."),
            new[] {
                L(Loc.T("Выключено", "Off"), ("effects.antialiasing", "0")),
                L(Loc.T("Слабое", "Light"), ("effects.antialiasing", "1")),
                L(Loc.T("Оптимальное", "Optimal"), ("effects.antialiasing", "2")),
                L(Loc.T("Сильное", "Strong"), ("effects.antialiasing", "3")),
            }),
        new("mirrors", Loc.T("Отражения зеркал и стёкол", "Mirror and glass reflections"), Loc.T("Планарные отражения. Нужны в основном на кастомных картах.", "Planar reflections. Mostly needed on custom maps."),
            new[] {
                L(Loc.T("Выключены", "Off"), ("reflection.planarreflections", "False")),
                L(Loc.T("Включены", "On"), ("reflection.planarreflections", "True")),
            }),
    };

    public static readonly GraphicsPreset[] Presets =
    {
        new(Loc.T("Производительность", "Performance"), Loc.T("Максимум FPS на слабом ПК", "Maximum FPS on a weak PC"),
            new() { ["shadows"] = 0, ["textures"] = 1, ["lighting"] = 0, ["trees"] = 0, ["water"] = 0, ["grass"] = 0, ["clouds"] = 0, ["aa"] = 0, ["mirrors"] = 0 }),
        new(Loc.T("Комбат", "Combat"), Loc.T("Лучшая видимость противников", "Best enemy visibility"),
            new() { ["shadows"] = 1, ["textures"] = 2, ["lighting"] = 0, ["trees"] = 1, ["water"] = 0, ["grass"] = 0, ["clouds"] = 0, ["aa"] = 1, ["mirrors"] = 0 }),
        new(Loc.T("Баланс", "Balance"), Loc.T("Картинка и FPS поровну", "Even split of looks and FPS"),
            new() { ["shadows"] = 2, ["textures"] = 2, ["lighting"] = 1, ["trees"] = 1, ["water"] = 1, ["grass"] = 1, ["clouds"] = 1, ["aa"] = 2, ["mirrors"] = 0 }),
        new(Loc.T("Графика", "Quality"), Loc.T("Для мощного ПК и записи видео", "For a powerful PC and recording video"),
            new() { ["shadows"] = 3, ["textures"] = 3, ["lighting"] = 2, ["trees"] = 2, ["water"] = 2, ["grass"] = 2, ["clouds"] = 2, ["aa"] = 3, ["mirrors"] = 1 }),
    };
}

public sealed record CommandInfo(string Category, string Title, string Command);

public sealed record ReadyBind(string Title, string Description, string Command, string? CountLabel = null, int DefaultCount = 0)
{
    public string Build(int count) => CountLabel == null ? Command : Command.Replace("{n}", count.ToString());
}

public static class BindCatalog
{
    public static readonly CommandInfo[] Commands =
    {
        new(Loc.T("Движение", "Movement"), Loc.T("Вперёд", "Forward"), "+forward"), new(Loc.T("Движение", "Movement"), Loc.T("Назад", "Backward"), "+backward"), new(Loc.T("Движение", "Movement"), Loc.T("Влево", "Left"), "+left"),
        new(Loc.T("Движение", "Movement"), Loc.T("Вправо", "Right"), "+right"), new(Loc.T("Движение", "Movement"), Loc.T("Прыжок", "Jump"), "+jump"), new(Loc.T("Движение", "Movement"), Loc.T("Присесть", "Crouch"), "+duck"),
        new(Loc.T("Движение", "Movement"), Loc.T("Бег", "Sprint"), "+sprint"), new(Loc.T("Движение", "Movement"), Loc.T("Осмотреться (ALT)", "Look around (ALT)"), "+altlook"),
        new(Loc.T("Бой", "Combat"), Loc.T("Атака", "Attack"), "+attack"), new(Loc.T("Бой", "Combat"), Loc.T("Прицелиться", "Aim"), "+attack2"), new(Loc.T("Бой", "Combat"), Loc.T("Перезарядка", "Reload"), "+reload"),
        new(Loc.T("Бой", "Combat"), Loc.T("Убрать предмет из рук", "Holster item"), "+holsteritem"), new(Loc.T("Бой", "Combat"), Loc.T("Использовать", "Use"), "+use"),
        new(Loc.T("Слоты", "Slots"), Loc.T("Слот 1", "Slot 1"), "+slot1"), new(Loc.T("Слоты", "Slots"), Loc.T("Слот 2", "Slot 2"), "+slot2"), new(Loc.T("Слоты", "Slots"), Loc.T("Слот 3", "Slot 3"), "+slot3"),
        new(Loc.T("Слоты", "Slots"), Loc.T("Слот 4", "Slot 4"), "+slot4"), new(Loc.T("Слоты", "Slots"), Loc.T("Слот 5", "Slot 5"), "+slot5"), new(Loc.T("Слоты", "Slots"), Loc.T("Слот 6", "Slot 6"), "+slot6"),
        new(Loc.T("Слоты", "Slots"), Loc.T("Следующий слот", "Next slot"), "+invnext"), new(Loc.T("Слоты", "Slots"), Loc.T("Предыдущий слот", "Previous slot"), "+invprev"),
        new(Loc.T("Интерфейс", "Interface"), Loc.T("Инвентарь", "Inventory"), "inventory.toggle"), new(Loc.T("Интерфейс", "Interface"), Loc.T("Меню крафта", "Craft menu"), "inventory.togglecrafting"),
        new(Loc.T("Интерфейс", "Interface"), Loc.T("Карта", "Map"), "+map"), new(Loc.T("Интерфейс", "Interface"), Loc.T("Центрировать карту на себе", "Center map on me"), "+focusmap"),
        new(Loc.T("Интерфейс", "Interface"), Loc.T("Открыть чат", "Open chat"), "chat.open"), new(Loc.T("Интерфейс", "Interface"), Loc.T("Консоль", "Console"), "consoletoggle"),
        new(Loc.T("Интерфейс", "Interface"), Loc.T("Жесты", "Gestures"), "+gestures"), new(Loc.T("Интерфейс", "Interface"), Loc.T("Меню клана", "Clan menu"), "clan.toggleclan"),
        new(Loc.T("Интерфейс", "Interface"), Loc.T("Поставить метку (пинг)", "Place a marker (ping)"), "+ping"), new(Loc.T("Интерфейс", "Interface"), Loc.T("Быстрый лут", "Quick loot"), "+hoverloot"),
        new(Loc.T("Интерфейс", "Interface"), Loc.T("Голосовой чат", "Voice chat"), "+voice"), new(Loc.T("Интерфейс", "Interface"), Loc.T("Сменить место в транспорте", "Switch seat in vehicle"), "swapseats"),
        new(Loc.T("Интерфейс", "Interface"), Loc.T("Фонарик / лазер", "Flashlight / laser"), "lighttoggle"), new(Loc.T("Интерфейс", "Interface"), Loc.T("Журнал боя", "Combat log"), "combatlog"),
        new(Loc.T("Интерфейс", "Interface"), Loc.T("Компас (вкл/выкл)", "Compass (on/off)"), "graphics.compass 0~graphics.compass 1"),
        new(Loc.T("Интерфейс", "Interface"), Loc.T("Чат (вкл/выкл)", "Chat (on/off)"), "graphics.chat false~graphics.chat true"),
        new(Loc.T("Интерфейс", "Interface"), Loc.T("Ники игроков (вкл/выкл)", "Player names (on/off)"), "nametags.enabled false~nametags.enabled true"),
        new(Loc.T("Звук", "Sound"), Loc.T("Звук игры (вкл/выкл)", "Game sound (on/off)"), "audio.master 0~audio.master 1"),
        new(Loc.T("Звук", "Sound"), Loc.T("Голоса (вкл/выкл)", "Voices (on/off)"), "audio.voices 0~audio.voices 1"),
        new(Loc.T("Звук", "Sound"), Loc.T("Музыка (вкл/выкл)", "Music (on/off)"), "audio.musicvolume 0~audio.musicvolume 0.5"),
        new(Loc.T("Графика", "Graphics"), Loc.T("Показ FPS (F8, по кругу)", "FPS display (F8, cycles)"), "global.perf 0~global.perf 1~global.perf 2~global.perf 6"),
        new(Loc.T("Графика", "Graphics"), Loc.T("Ограничить FPS 60 / без лимита", "Limit FPS to 60 / unlimited"), "fps.limit 60~fps.limit -1"),
        new(Loc.T("Графика", "Graphics"), Loc.T("Угол обзора 70 / 90", "Field of view 70 / 90"), "graphics.fov 70~graphics.fov 90"),
        new(Loc.T("Графика", "Graphics"), Loc.T("Дальность 500 / 2500 (туман)", "Draw distance 500 / 2500 (fog)"), "graphics.drawdistance 500~graphics.drawdistance 2500"),
        new(Loc.T("Графика", "Graphics"), Loc.T("Сглаживание выкл / SMAA", "Anti-aliasing off / SMAA"), "effects.antialiasing 0~effects.antialiasing 2"),
        new(Loc.T("Графика", "Graphics"), Loc.T("Рисунки на табличках (вкл/выкл)", "Sign drawings (on/off)"), "global.censorsigns true~global.censorsigns false"),
        new(Loc.T("Мышь", "Mouse"), Loc.T("Чувствительность 0.5 / 1", "Sensitivity 0.5 / 1"), "input.sensitivity 0.5~input.sensitivity 1"),
        new(Loc.T("Память", "Memory"), Loc.T("Очистить память", "Clear memory"), "gc.collect;pool.clear_memory;pool.clear_prefabs;pool.clear_assets"),
        new(Loc.T("Разное", "Misc"), Loc.T("Суицид", "Suicide"), "kill"),
        new(Loc.T("Админ", "Admin"), Loc.T("Полёт (noclip)", "Fly (noclip)"), "noclip"), new(Loc.T("Админ", "Admin"), Loc.T("Бессмертие (вкл/выкл)", "God mode (on/off)"), "global.god true~global.god false"),
        new(Loc.T("Админ", "Admin"), Loc.T("Свободная камера", "Free camera"), "debugcamera"), new(Loc.T("Админ", "Admin"), Loc.T("Телепорт на метку карты", "Teleport to map marker"), "teleport2marker"),
        new(Loc.T("Админ", "Admin"), Loc.T("Полдень", "Noon"), "env.time 12"),
    };

    public static readonly ReadyBind[] Ready =
    {
        new(Loc.T("Автобег", "Auto run"), Loc.T("Персонаж бежит вперёд, пока не нажмёте W.", "Your character runs forward until you press W."), "forward;sprint"),
        new(Loc.T("Автоудар", "Auto hit"), Loc.T("Персонаж бьёт без остановки, пока не нажмёте ЛКМ. Удобно для добычи.", "Your character keeps hitting until you press the left mouse button. Handy for gathering."), "attack"),
        new(Loc.T("Очистка памяти", "Memory cleanup"), Loc.T("Чистит неиспользуемую память игры: помогает от фризов после долгой игры.", "Frees unused game memory: helps against stutters after a long session."), "gc.collect;pool.clear_memory;pool.clear_prefabs;pool.clear_assets"),
        new(Loc.T("Суицид", "Suicide"), Loc.T("Мгновенно убивает персонажа.", "Kills your character instantly."), "kill"),
        new(Loc.T("Автокрафт бинтов", "Auto craft bandages"), Loc.T("Ставит в очередь крафта указанное количество бинтов.", "Queues the given number of bandages for crafting."), "craft.add -2072273936 {n}", Loc.T("Количество бинтов", "Number of bandages"), 2),
        new(Loc.T("Автокрафт шприцев", "Auto craft syringes"), Loc.T("Ставит в очередь крафта указанное количество шприцев.", "Queues the given number of syringes for crafting."), "craft.add 1079279582 {n}", Loc.T("Количество шприцев", "Number of syringes"), 2),
        new(Loc.T("Карта с центровкой", "Centered map"), Loc.T("Карта всегда открывается с вашей меткой по центру.", "The map always opens with your marker in the center."), "+map;+focusmap"),
        new(Loc.T("Противотуманка", "Fog lights"), Loc.T("Переключает дальность прорисовки: в тумане видно лучше.", "Toggles the draw distance: you see better in fog."), "graphics.drawdistance 500~graphics.drawdistance 2500"),
        new(Loc.T("Тишина", "Silence"), Loc.T("Переключает звук игры: выкл / вкл.", "Toggles game sound off / on."), "audio.master 0~audio.master 1"),
        new(Loc.T("Без голосов", "No voices"), Loc.T("Переключает голосовой чат: выкл / вкл.", "Toggles voice chat off / on."), "audio.voices 0~audio.voices 1"),
        new(Loc.T("Без чата", "No chat"), Loc.T("Прячет и показывает игровой чат.", "Hides and shows the game chat."), "graphics.chat false~graphics.chat true"),
        new(Loc.T("Скрыть таблички", "Hide signs"), Loc.T("Прячет и показывает рисунки на табличках.", "Hides and shows drawings on signs."), "global.censorsigns true~global.censorsigns false"),
        new(Loc.T("Радиус курсора", "Cursor radius"), Loc.T("Переключает радиус выбора объектов: удобно для стройки и ящиков.", "Toggles the object pick radius: handy for building and boxes."), "client.lookatradius 0~client.lookatradius 0.2~client.lookatradius 1"),
        new(Loc.T("Показ FPS", "FPS display"), Loc.T("Переключает окно производительности.", "Toggles the performance window."), "global.perf 1~global.perf 0"),
    };

    /// <summary>Friendly name for a command line from keys.cfg, if we know it.</summary>
    public static string? Describe(string command)
    {
        var known = Commands.FirstOrDefault(c => string.Equals(c.Command, command, StringComparison.OrdinalIgnoreCase));
        if (known != null) return known.Title;
        var ready = Ready.FirstOrDefault(r => r.CountLabel == null && string.Equals(r.Command, command, StringComparison.OrdinalIgnoreCase));
        return ready?.Title;
    }
}
