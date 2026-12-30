using Pallasite.API;

namespace Pallasite.Game;

public static partial class Texts
{
    /// <summary>The name a player reads for a map, as on the portals of the big map (24 letters at most)</summary>
    public static class Places
    {
        private static readonly Text Spiders = new("places.spiders", "Caverna das Aranhas", "Spider Dungeon");
        private static readonly Text Monkeys = new("places.monkeys", "Caverna dos Macacos", "Monkey Dungeon");
        private static readonly Text Exile = new("places.exile", "Gruta das Almas", "Grotto of Exile");

        /// <summary>For a map with no name here</summary>
        public static readonly Text Unknown = new("places.unknown", "Portal", "Portal");

        internal static readonly Dictionary<string, Text> Names = new(StringComparer.OrdinalIgnoreCase)
        {
            ["metin2_map_a1"] = new("places.a1", "Yongan", "Yongan"),
            ["metin2_map_a3"] = new("places.a3", "Yayang", "Yayang"),
            ["metin2_map_b1"] = new("places.b1", "Joan", "Joan"),
            ["metin2_map_b3"] = new("places.b3", "Bokjung", "Bokjung"),
            ["metin2_map_c1"] = new("places.c1", "Pyungmoo", "Pyungmoo"),
            ["metin2_map_c3"] = new("places.c3", "Bakra", "Bakra"),
            ["map_n_threeway"] = new("places.orcs", "Vale Seungryong", "Seungryong Valley"),
            ["metin2_map_n_desert_01"] = new("places.yongbi", "Deserto Yongbi", "Yongbi Desert"),
            ["map_n_snowm_01"] = new("places.sohan", "Montanha Sohan", "Mount Sohan"),
            ["metin2_map_n_flame_01"] = new("places.fire", "Terra do Fogo", "Doyyumhwan"),
            ["metin2_map_milgyo"] = new("places.hwang", "Templo Hwang", "Hwang Temple"),
            ["metin2_map_trent"] = new("places.lungsam", "Floresta Fantasma", "Lungsam"),
            ["metin2_map_trent02"] = new("places.red-wood", "Bosque Rubro", "Red Forest"),
            ["metin2_map_WL_01"] = new("places.snakefield", "Planície Seca", "Snakefield"),
            ["metin2_map_nusluck01"] = new("places.giants", "Terra dos Gigantes", "Land of Giants"),
            ["Metin2_map_CapeDragonHead"] = new("places.dragon-cape", "Cabo Fogo de Dragão", "Cape Dragon Fire"),
            ["metin2_map_BayBlackSand"] = new("places.nephrite", "Baía de Nephrite", "Nephrite Bay"),
            ["metin2_map_Mt_Thunder"] = new("places.thunder", "Montanhas do Trovão", "Thunder Mountains"),
            ["metin2_map_dawnmistwood"] = new("places.gautama", "Falésia de Gautama", "Gautama Cliff"),
            ["metin2_map_guild_01"] = new("places.guild-01", "Jungrang", "Jungrang"),
            ["metin2_map_guild_02"] = new("places.guild-02", "Waryong", "Waryong"),
            ["metin2_map_guild_03"] = new("places.guild-03", "Imha", "Imha"),
            ["metin2_map_deviltower1"] = new("places.demon-tower", "Torre Demoníaca", "Demon Tower"),
            ["metin2_map_spiderdungeon"] = Spiders, ["metin2_map_spiderdungeon_02"] = Spiders, ["metin2_map_spiderdungeon_03"] = Spiders,
            ["metin2_map_monkey_dungeon_11"] = Monkeys, ["metin2_map_monkey_dungeon_12"] = Monkeys, ["metin2_map_monkey_dungeon_13"] = Monkeys, ["metin2_map_monkey_dungeon2"] = Monkeys, ["metin2_map_monkey_dungeon3"] = Monkeys,
            ["metin2_map_skipia_dungeon_01"] = Exile, ["metin2_map_skipia_dungeon_02"] = Exile,
        };

        public static Text Of(string map) => Names.GetValueOrDefault(map, Unknown);
    }
}
