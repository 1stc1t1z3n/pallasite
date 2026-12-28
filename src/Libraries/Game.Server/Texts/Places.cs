using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The name a player reads for a map, as on the portals of the big map (24 letters at most)</summary>
    public static class Places
    {
        private static readonly Text Spiders = new("places.spiders", "Gruta das Aranhas", "Spider Cave");
        private static readonly Text Monkeys = new("places.monkeys", "Gruta dos Macacos", "Monkey Cave");
        private static readonly Text Exile = new("places.exile", "Gruta do Exílio", "Grotto of Exile");

        /// <summary>For a map with no name here</summary>
        public static readonly Text Unknown = new("places.unknown", "Portal", "Portal");

        internal static readonly Dictionary<string, Text> Names = new(StringComparer.OrdinalIgnoreCase)
        {
            ["metin2_map_a1"] = new("places.a1", "Yongan", "Yongan"),
            ["metin2_map_a3"] = new("places.a3", "Jungrang", "Jungrang"),
            ["metin2_map_b1"] = new("places.b1", "Joan", "Joan"),
            ["metin2_map_b3"] = new("places.b3", "Waryong", "Waryong"),
            ["metin2_map_c1"] = new("places.c1", "Pyungmoo", "Pyungmoo"),
            ["metin2_map_c3"] = new("places.c3", "Imha", "Imha"),
            ["map_n_threeway"] = new("places.seungryong", "Vale de Seungryong", "Seungryong Valley"),
            ["metin2_map_n_desert_01"] = new("places.yongbi", "Deserto de Yongbi", "Yongbi Desert"),
            ["map_n_snowm_01"] = new("places.sohan", "Monte Sohan", "Mount Sohan"),
            ["metin2_map_n_flame_01"] = new("places.fire", "Terra de Fogo", "Fire Land"),
            ["metin2_map_milgyo"] = new("places.hwang", "Templo Hwang", "Hwang Temple"),
            ["metin2_map_trent"] = new("places.ghost-wood", "Floresta Fantasma", "Ghost Forest"),
            ["metin2_map_trent02"] = new("places.red-wood", "Floresta Vermelha", "Red Forest"),
            ["metin2_map_deviltower1"] = new("places.demon-tower", "Torre dos Demónios", "Demon Tower"),
            ["metin2_map_spiderdungeon"] = Spiders, ["metin2_map_spiderdungeon_02"] = Spiders, ["metin2_map_spiderdungeon_03"] = Spiders,
            ["metin2_map_monkey_dungeon_11"] = Monkeys, ["metin2_map_monkey_dungeon2"] = Monkeys, ["metin2_map_monkey_dungeon3"] = Monkeys,
            ["metin2_map_skipia_dungeon_01"] = Exile, ["metin2_map_skipia_dungeon_02"] = Exile,
        };

        public static Text Of(string map) => Names.GetValueOrDefault(map, Unknown);
    }
}
