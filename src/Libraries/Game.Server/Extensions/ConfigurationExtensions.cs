using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;

namespace Pallasite.Game.Extensions;

public static class ConfigurationExtensions
{
    /// <summary>The built-in defaults, under every other source whenever this is called: settings files, environment and command line win</summary>
    public static IConfigurationBuilder AddPallasiteDefaults(this IConfigurationBuilder config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var first = 0;
        void Add(Dictionary<string, string?> values) => config.Sources.Insert(first++, new MemoryConfigurationSource { InitialData = values });

        // Empire Start Locations
        Add(new Dictionary<string, string?>
        {
            {"game:empire:0:x", "0"}, // Ignored
            {"game:empire:0:y", "0"},
            {"game:empire:1:x", "475000"}, // Red
            {"game:empire:1:y", "966100"},
            {"game:empire:2:x", "60000"}, // Yellow
            {"game:empire:2:y", "156000"},
            {"game:empire:3:x", "963400"}, // Blue
            {"game:empire:3:y", "278200"},
        });

        // Character Stats, one entry per job (warrior, ninja, sura, shaman, lycan); both genders share it
        Add(new Dictionary<string, string?>
        {
            {"job:0:Id", "0"},
            {"job:0:Name", "warrior"},
            {"job:0:St", "6"},
            {"job:0:Ht", "4"},
            {"job:0:Dx", "3"},
            {"job:0:Iq", "3"},
            {"job:0:StartHp", "600"},
            {"job:0:StartSp", "200"},
            {"job:0:HpPerHt", "40"},
            {"job:0:SpPerIq", "20"},
            {"job:0:HpPerLevelMin", "36"},
            {"job:0:HpPerLevelMax", "44"},
            {"job:0:SpPerLevelMin", "18"},
            {"job:0:SpPerLevelMax", "22"},
            {"job:0:AttackStatus", "ST"}, // the stat of the attack grade with ST
            {"job:1:Id", "1"},
            {"job:1:Name", "assassin"},
            {"job:1:St", "4"},
            {"job:1:Ht", "3"},
            {"job:1:Dx", "6"},
            {"job:1:Iq", "3"},
            {"job:1:StartHp", "650"},
            {"job:1:StartSp", "200"},
            {"job:1:HpPerHt", "40"},
            {"job:1:SpPerIq", "20"},
            {"job:1:HpPerLevelMin", "36"},
            {"job:1:HpPerLevelMax", "44"},
            {"job:1:SpPerLevelMin", "18"},
            {"job:1:SpPerLevelMax", "22"},
            {"job:1:AttackStatus", "DX"}, // the stat of the attack grade with ST
            {"job:2:Id", "2"},
            {"job:2:Name", "sura"},
            {"job:2:St", "5"},
            {"job:2:Ht", "3"},
            {"job:2:Dx", "3"},
            {"job:2:Iq", "5"},
            {"job:2:StartHp", "650"},
            {"job:2:StartSp", "200"},
            {"job:2:HpPerHt", "40"},
            {"job:2:SpPerIq", "20"},
            {"job:2:HpPerLevelMin", "36"},
            {"job:2:HpPerLevelMax", "44"},
            {"job:2:SpPerLevelMin", "18"},
            {"job:2:SpPerLevelMax", "22"},
            {"job:2:AttackStatus", "ST"}, // the stat of the attack grade with ST
            {"job:3:Id", "3"},
            {"job:3:Name", "shamana"},
            {"job:3:St", "3"},
            {"job:3:Ht", "4"},
            {"job:3:Dx", "3"},
            {"job:3:Iq", "6"},
            {"job:3:StartHp", "700"},
            {"job:3:StartSp", "200"},
            {"job:3:HpPerHt", "40"},
            {"job:3:SpPerIq", "20"},
            {"job:3:HpPerLevelMin", "36"},
            {"job:3:HpPerLevelMax", "44"},
            {"job:3:SpPerLevelMin", "18"},
            {"job:3:SpPerLevelMax", "22"},
            {"job:3:AttackStatus", "IQ"}, // the stat of the attack grade with ST
            // the Lycan (Game:Lycan). Points and HP: public wiki pages; the base SP has no public source (the others' 200)
            {"job:4:Id", "4"},
            {"job:4:Name", "lycan"},
            {"job:4:St", "2"},
            {"job:4:Ht", "6"},
            {"job:4:Dx", "6"},
            {"job:4:Iq", "2"},
            {"job:4:StartHp", "600"},
            {"job:4:StartSp", "200"},
            {"job:4:HpPerHt", "40"},
            {"job:4:SpPerIq", "20"},
            {"job:4:HpPerLevelMin", "36"},
            {"job:4:HpPerLevelMax", "44"},
            {"job:4:SpPerLevelMin", "18"},
            {"job:4:SpPerLevelMax", "22"},
            {"job:4:AttackStatus", "HT"},
        });

        // the spirit and metin stones are lists, joined by index in configuration: their defaults are in DropOptions, for who sets none

        return config;
    }
}
