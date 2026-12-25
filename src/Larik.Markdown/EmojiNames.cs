using Markdig.Extensions.Emoji;

namespace Larik.Markdown;

/// <summary>The names GitHub gives to emoji. Names only: a smiley such as :) stays as written.</summary>
public static class EmojiNames
{
    /// <summary>
    /// What Markdig 1.8.0 lacks, or shows differently, of the names in GitHub's gemoji 4.1.0 (MIT):
    /// a name, a space and its emoji.
    /// </summary>
    private const string Newer = """
        abacus 🧮 accordion 🪗 adhesive_bandage 🩹 anatomical_heart 🫀 artist 🧑‍🎨 astronaut 🧑‍🚀 auto_rickshaw 🛺 axe 🪓 badger 🦡 bagel 🥯
        bald_man 👨‍🦲 bald_woman 👩‍🦲 ballet_shoes 🩰 banjo 🪕 basket 🧺 basketball_man ⛹️‍♂️ basketball_woman ⛹️‍♀️ beans 🫘 beaver 🦫
        beetle 🪲 bell_pepper 🫑 beverage_box 🧃 bison 🦬 biting_lip 🫦 black_bird 🐦‍⬛ black_cat 🐈‍⬛ blonde_woman 👱‍♀️ blue_square 🟦
        blueberries 🫐 bone 🦴 boomerang 🪃 bricks 🧱 bride_with_veil 👰‍♀️ broom 🧹 brown_circle 🟤 brown_heart 🤎 brown_square 🟫
        bubble_tea 🧋 bubbles 🫧 bucket 🪣 butter 🧈 carpentry_saw 🪚 chair 🪑 cockroach 🪳 coin 🪙 cold_face 🥶 compass 🧭 cook 🧑‍🍳 coral 🪸
        crutch 🩼 cupcake 🧁 curly_haired_man 👨‍🦱 curly_haired_woman 👩‍🦱 deaf_man 🧏‍♂️ deaf_person 🧏 deaf_woman 🧏‍♀️ disguised_face 🥸
        diving_mask 🤿 diya_lamp 🪔 dna 🧬 dodo 🦤 donkey 🫏 dotted_line_face 🫥 drop_of_blood 🩸 ear_with_hearing_aid 🦻 egg 🥚 elevator 🛗
        email 📧 empty_nest 🪹 england 🏴󠁧󠁢󠁥󠁮󠁧󠁿 european_union 🇪🇺 face_exhaling 😮‍💨 face_holding_back_tears 🥹 face_in_clouds 😶‍🌫️
        face_with_diagonal_mouth 🫤 face_with_open_eyes_and_hand_over_mouth 🫢 face_with_peeking_eye 🫣 face_with_spiral_eyes 😵‍💫
        factory_worker 🧑‍🏭 falafel 🧆 farmer 🧑‍🌾 feather 🪶 fire_extinguisher 🧯 firecracker 🧨 firefighter 🧑‍🚒 flamingo 🦩 flat_shoe 🥿
        flatbread 🫓 flute 🪈 fly 🪰 flying_disc 🥏 folding_hand_fan 🪭 fondue 🫕 foot 🦶 fu 🖕 garlic 🧄 ginger_root 🫚 goggles 🥽 goose 🪿
        green_circle 🟢 green_square 🟩 grey_heart 🩶 guardsman 💂‍♂️ guide_dog 🦮 hair_pick 🪮 hamsa 🪬
        hand_with_index_finger_and_thumb_crossed 🫰 headstone 🪦 health_worker 🧑‍⚕️ heart_hands 🫶 heart_on_fire ❤️‍🔥 heavy_equals_sign 🟰
        hiking_boot 🥾 hindu_temple 🛕 hippopotamus 🦛 hook 🪝 hot_face 🥵 hut 🛖 hyacinth 🪻 ice_cube 🧊 identification_card 🪪
        index_pointing_at_the_viewer 🫵 jar 🫙 jellyfish 🪼 jigsaw 🧩 judge 🧑‍⚖️ kangaroo 🦘 khanda 🪯 kite 🪁 kneeling_man 🧎‍♂️
        kneeling_person 🧎 kneeling_woman 🧎‍♀️ knot 🪢 lab_coat 🥼 lacrosse 🥍 ladder 🪜 lady_beetle 🐞 leafy_green 🥬 leftwards_hand 🫲
        leftwards_pushing_hand 🫷 leg 🦵 light_blue_heart 🩵 llama 🦙 lobster 🦞 long_drum 🪘 lotion_bottle 🧴 lotus 🪷 low_battery 🪫
        luggage 🧳 lungs 🫁 magic_wand 🪄 magnet 🧲 mammoth 🦣 man_beard 🧔‍♂️ man_feeding_baby 👨‍🍼 man_in_manual_wheelchair 👨‍🦽
        man_in_motorized_wheelchair 👨‍🦼 man_in_tuxedo 🤵‍♂️ man_with_probing_cane 👨‍🦯 man_with_turban 👳‍♂️ man_with_veil 👰‍♂️
        mandarin 🍊 mango 🥭 manual_wheelchair 🦽 maracas 🪇 mate 🧉 mechanic 🧑‍🔧 mechanical_arm 🦾 mechanical_leg 🦿 melting_face 🫠
        mending_heart ❤️‍🩹 microbe 🦠 military_helmet 🪖 mirror 🪞 mirror_ball 🪩 moon_cake 🥮 moose 🫎 mosquito 🦟 motorized_wheelchair 🦼
        mouse_trap 🪤 mx_claus 🧑‍🎄 nazar_amulet 🧿 nest_with_eggs 🪺 nesting_dolls 🪆 ng_man 🙅‍♂️ ng_woman 🙅‍♀️ ninja 🥷 office_worker 🧑‍💼
        ok_woman 🙆‍♀️ olive 🫒 one_piece_swimsuit 🩱 onion 🧅 orange 🍊 orange_circle 🟠 orange_square 🟧 orangutan 🦧 otter 🦦 oyster 🦪
        palm_down_hand 🫳 palm_up_hand 🫴 parachute 🪂 parrot 🦜 partying_face 🥳 pea_pod 🫛 peacock 🦚 people_hugging 🫂 person_bald 🧑‍🦲
        person_curly_hair 🧑‍🦱 person_feeding_baby 🧑‍🍼 person_in_manual_wheelchair 🧑‍🦽 person_in_motorized_wheelchair 🧑‍🦼
        person_in_tuxedo 🤵 person_red_hair 🧑‍🦰 person_white_hair 🧑‍🦳 person_with_crown 🫅 person_with_probing_cane 🧑‍🦯
        person_with_veil 👰 petri_dish 🧫 pickup_truck 🛻 pilot 🧑‍✈️ pinata 🪅 pinched_fingers 🤌 pinching_hand 🤏 pink_heart 🩷 placard 🪧
        playground_slide 🛝 pleading_face 🥺 plunger 🪠 polar_bear 🐻‍❄️ potted_plant 🪴 pouring_liquid 🫗 pout 😡 pregnant_man 🫃
        pregnant_person 🫄 probing_cane 🦯 purple_circle 🟣 purple_square 🟪 raccoon 🦝 razor 🪒 receipt 🧾 red_envelope 🧧 red_haired_man 👨‍🦰
        red_haired_woman 👩‍🦰 red_square 🟥 rightwards_hand 🫱 rightwards_pushing_hand 🫸 ring_buoy 🛟 ringed_planet 🪐 rock 🪨
        roll_of_paper 🧻 roller_skate 🛼 safety_pin 🧷 safety_vest 🦺 salt 🧂 saluting_face 🫡 sari 🥻 sassy_man 💁‍♂️ sassy_woman 💁‍♀️
        scientist 🧑‍🔬 scotland 🏴󠁧󠁢󠁳󠁣󠁴󠁿 screwdriver 🪛 seal 🦭 service_dog 🐕‍🦺 sewing_needle 🪡 shaking_face 🫨 shorts 🩳 singer 🧑‍🎤
        skateboard 🛹 skunk 🦨 sloth 🦥 smiling_face_with_tear 🥲 smiling_face_with_three_hearts 🥰 soap 🧼 softball 🥎 sponge 🧽
        standing_man 🧍‍♂️ standing_person 🧍 standing_woman 🧍‍♀️ stethoscope 🩺 student 🧑‍🎓 superhero 🦸 superhero_man 🦸‍♂️
        superhero_woman 🦸‍♀️ supervillain 🦹 supervillain_man 🦹‍♂️ supervillain_woman 🦹‍♀️ swan 🦢 swim_brief 🩲 tamale 🫔 teacher 🧑‍🏫
        teapot 🫖 technologist 🧑‍💻 teddy_bear 🧸 test_tube 🧪 thong_sandal 🩴 thread 🧵 toolbox 🧰 tooth 🦷 toothbrush 🪥
        transgender_flag 🏳️‍⚧️ transgender_symbol ⚧️ troll 🧌 waffle 🧇 wales 🏴󠁧󠁢󠁷󠁬󠁳󠁿 wheel 🛞 white_haired_man 👨‍🦳
        white_haired_woman 👩‍🦳 white_heart 🤍 window 🪟 wing 🪽 wireless 🛜 woman_beard 🧔‍♀️ woman_feeding_baby 👩‍🍼
        woman_in_manual_wheelchair 👩‍🦽 woman_in_motorized_wheelchair 👩‍🦼 woman_in_tuxedo 🤵‍♀️ woman_with_probing_cane 👩‍🦯
        woman_with_veil 👰‍♀️ wood 🪵 woozy_face 🥴 worm 🪱 x_ray 🩻 yarn 🧶 yawning_face 🥱 yellow_circle 🟡 yellow_square 🟨 yo_yo 🪀
        """;

    private static readonly Lazy<IReadOnlyList<(string Name, string Emoji)>> all = new(() =>
        [.. Shortcodes().Select(e => (Name: e.Key.Trim(':'), Emoji: e.Value)).OrderBy(e => e.Name.Length).ThenBy(e => e.Name, StringComparer.Ordinal)]);

    /// <summary>What a writer sees first when nothing is typed yet.</summary>
    private static readonly string[] Common = ["smile", "joy", "heart", "+1", "tada", "rocket", "eyes", "fire"];

    private static readonly Lazy<IReadOnlyList<(string Name, string Emoji)>> browsed = new(() =>
        [.. all.Value.OrderBy(e => Array.IndexOf(Common, e.Name) is >= 0 and var at ? at : Common.Length).ThenBy(e => e.Name, StringComparer.Ordinal)]);

    /// <summary>
    /// Every name when nothing is typed, some common ones first and then by the alphabet. Otherwise
    /// the names that begin with what was typed, the shortest first, and then those with a later word that does.
    /// </summary>
    public static IReadOnlyList<(string Name, string Emoji)> Find(string typed)
    {
        if (typed.Length == 0)
        {
            return browsed.Value;
        }

        var start = typed.ToLowerInvariant();
        return
        [
            .. all.Value.Where(e => e.Name.StartsWith(start, StringComparison.Ordinal)),
            .. all.Value.Where(e => !e.Name.StartsWith(start, StringComparison.Ordinal) && e.Name.Contains($"_{start}", StringComparison.Ordinal)),
        ];
    }

    internal static EmojiMapping Mapping() => new(Shortcodes(), new Dictionary<string, string>());

    private static IDictionary<string, string> Shortcodes()
    {
        var names = EmojiMapping.GetDefaultEmojiShortcodeToUnicode();
        var parts = Newer.Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i += 2)
        {
            names[$":{parts[i]}:"] = parts[i + 1];
        }

        return names;
    }
}
