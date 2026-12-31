using Core.Persistence.Extensions;
using Game.Caching.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.Core.Utils;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.API.Features;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.World;
using Pallasite.API.PluginTypes;
using Pallasite.Core.Event;
using Pallasite.Extensions;
using Pallasite.Game.Commands;
using Pallasite.Game.Drops;
using Pallasite.Game.Persistence.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Quest;
using Pallasite.Game.Services;
using Pallasite.Game.Shops;
using Pallasite.Game.Persistence;
using Pallasite.Management;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Extensions;

public static class ServiceExtensions
{
    /// <summary>
    /// The <c>Game</c> section, validated at start, and <see cref="BattleSettings"/>, which keeps its last valid
    /// battle values when a reload is refused
    /// </summary>
    internal static IServiceCollection AddGameOptions(this IServiceCollection services)
    {
        // ValidateOnStart resolves the monitor of each validated type: without this a refused reload throws on the thread that reloads.
        // One by one: the logger's own options go through a monitor too, so the cache cannot be the open generic
        services.KeepLastValidOptions<GameOptions>().KeepLastValidOptions<HostingOptions>().KeepLastValidOptions<MovementOptions>()
            .KeepLastValidOptions<WriteBehindOptions>().KeepLastValidOptions<GmCommandLogOptions>();

        // the three numbers that were keys of Game:Special are entries of Game:Special:Kinds now: an old key is ignored, and the start says so
        services.AddOptions<GameOptions>().PostConfigure<IServiceProvider>((_, provider) =>
        {
            var section = provider.GetService<IConfiguration>()?.GetSection("Game:Special");
            var log = provider.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()?.CreateLogger("Game:Special");
            foreach (var key in (string[])["AlignmentByTimeItem", "AlignmentByKillItem", "DoubleDropItem"])
            {
                if (section?[key] is not null) log?.LogWarning("Game:Special:{Key} is no longer read: write the item in Game:Special:Kinds with its Effect (docs/guide/configuration/game.md)", key);
            }

            // the numbers of the first horse's test stand in its script
            var horse = provider.GetService<IConfiguration>()?.GetSection("Game:Horse");
            foreach (var key in (string[])["FirstLevel", "FirstTestMonster", "FirstTestKills", "FirstTestMinutes", "FirstPrice", "SealHours"])
            {
                if (horse?[key] is not null) log?.LogWarning("Game:Horse:{Key} is no longer read: copy quests/shipped/horse.quest to quests/ and change the number there (docs/guide/configuration/game.md)", key);
            }

            if (horse?["MedalItem"] is not null) log?.LogWarning("Game:Horse:MedalItem is no longer read: copy quests/shipped/horse_training.quest to quests/ and change the number there (docs/guide/guides/horse-training.md)");
            if (provider.GetService<IConfiguration>()?["Game:Skills:SoulStoneId"] is not null) log?.LogWarning("Game:Skills:SoulStoneId is no longer read: copy quests/shipped/soul_stone.quest to quests/ and change the number there (docs/guide/configuration/game.md)");
        });
        // here and not in the configuration: a shorter list of an owner would keep the end of the default one
        services.AddOptions<GameOptions>().PostConfigure(o =>
        {
            // the draw looks the monster up by halves: sorted once here, in whatever order they are written
            o.Drops.MetinStones = o.Drops.MetinStones.Count == 0 ? DropOptions.OriginalMetinStones : [.. o.Drops.MetinStones.OrderBy(m => m.MonsterProtoId)];
            if (o.Drops.SpiritStones.Count == 0) o.Drops.SpiritStones = DropOptions.OriginalSpiritStones;
        });
        services.AddOptions<GameOptions>().BindOptions("Game")
            .Validate(o => o.TickRate is >= GameOptions.MinTickRate and <= GameOptions.MaxTickRate,
                $"Game:TickRate must be between {GameOptions.MinTickRate} and {GameOptions.MaxTickRate}")
            .Validate(o => Languages.Parse(o.DefaultLanguage) is not null, "Game:DefaultLanguage is pt or en")
            .Validate(o => o.NameChange.Days is >= 0 and <= NameChangeOptions.MaxDays, "Game:NameChange:Days is 0 to 3650")
            .Validate(o => o.Guild.MaxMoney is >= 1 and <= int.MaxValue, "Game:Guild:MaxMoney is 1 to 2147483647: the client's field is a signed 32-bit number")
            .Validate(o => o.Guild is { WarMapReadySeconds: >= 0 and <= 3600, WarMapStopHours: >= 1 and <= 720, WarMapMaxCopies: >= 1 and <= 100, WarArenaKills: >= 1 and <= 10000 },
                "Game:Guild: WarMapReadySeconds goes from 0 to 3600, WarMapStopHours from 1 to 720, WarMapMaxCopies from 1 to 100 and WarArenaKills from 1 to 10000")
            .Validate<IServiceProvider>((o, provider) => BuiltInSettingsCheck.Faults(o.Drops, provider.GetService<IConfiguration>()) is not { Count: > 0 } faults
                ? true
                : throw new OptionsValidationException("Game", typeof(GameOptions), faults), "Game:Drops or job is not valid")
            .Validate(o => o.Drops.Delta.IsValid,
                $"Game:Drops:Delta:Boss and Game:Drops:Delta:Normal need {DeltaChances.Size} entries each " +
                "(level difference -15 to +15), or none for the original tables")
            .Validate(o => o.Dungeons.IsValid, DungeonOptions.Error)
            .Validate(o => o.Periods.Problem() is not { } problem ? true : throw new OptionsValidationException("Game", typeof(GameOptions), [problem]), "Game:Periods is not valid") // the text says which entry
            .Validate(o => o.Polymorph.IsValid, PolymorphOptions.Error)
            .Validate(o => o.Skills.WardAndBoost.IsValid, WardAndBoostOptions.Error)
            .Validate(o => o.Pvp.IsValid, PvpOptions.Error)
            .Validate(o => o.NewCharacter.IsValid, NewCharacterOptions.Error)
            .Validate(o => o.Storage.IsValid, StorageOptions.Error)
            .Validate(o => o.Belts.IsValid, BeltOptions.Error)
            .Validate(o => o.Portals.IsValid, $"Game:Portals:Radius goes from 1 to {PortalOptions.MaxRadius} and FightSeconds, WarpSeconds and GotoSeconds from 0 to 600")
            .Validate(o => o.Logout.IsValid, "Game:Logout:Seconds and FightSeconds go from 0 to 600")
            .Validate(o => o.ChannelsAreValid, GameOptions.ChannelsError)
            .Validate(o => o.Respawn.IsValid, RespawnOptions.Error)
            .Validate(o => o.Death.IsValid, DeathOptions.Error)
            .Validate(o => o.Death.Items.IsValid, DeathItemsOptions.Error)
            .Validate(o => o.Mining.Problem() is not { } problem ? true : throw new OptionsValidationException("Game", typeof(GameOptions), [problem]), "Game:Mining is not valid")
            .Validate(o => o.Special.Problem() is not { } problem ? true : throw new OptionsValidationException("Game", typeof(GameOptions), [problem]), "Game:Special is not valid") // the text says which entry
            .Validate(o => o.Quests.Limits is { MaxExperiencePercent: >= 0 and <= 100, MaxExperiencePercentDaily: >= 0 and <= 100 },
                "Game:Quests:Limits:MaxExperiencePercent and MaxExperiencePercentDaily go from 0 to 100")
            .Validate(o => o.Sash.IsValid,
                $"Game:Sash:MaxAbsorption must be between 1 and {SashOptions.OriginalMaxAbsorption}")
            .Validate(o => o.Rates.IsValid,
                $"Game:Rates:Exp needs a level (From) of 0 or more and a Rate between 0 and {RatesOptions.MaxRate}; " +
                $"Game:Rates:Item, GoldDrop and GoldAmount are between 0 and {RatesOptions.MaxRate}; " +
                $"Game:Rates:PartyBonus is empty or has {Pallasite.API.Game.Party.PartyData.MaxMembers - 1} values (2 to {Pallasite.API.Game.Party.PartyData.MaxMembers} members) from 0 to {RatesOptions.MaxPartyBonus}; Game:Rates:PartyTakePartSeconds and PartyBlessingMaxSeconds are 0 to 3600")
            .Validate(o => o.Party.IsValid,
                "Game:Party: CallFromLeadership 0 to 40, CallAnswerSeconds 1 to 120, CallWaitSeconds 0 to 3600, CallRetrySeconds 0 to 3600, CallFightSeconds 0 to 300, CallRadius 50 to 1000")
            .Validate(o => o.Battle.MobDamageRate >= 0 && o.Battle.ElementApplyCap >= 0 && o.Battle.MinAttackIntervalMs >= 0,
                "Game:Battle:MobDamageRate, Game:Battle:ElementApplyCap and Game:Battle:MinAttackIntervalMs cannot be negative")
            .Validate(o => o.Battle.RefusedAttacksToKick > 0, "Game:Battle:RefusedAttacksToKick must be above 0")
            .Validate(o => o.Battle.Aggro.IsValid,
                "Game:Battle:Aggro: the factors must be finite and above 0, HoldMs and DecayFlat cannot be negative, StepMs and the divisors must be above 0")
            .Validate(o => o.Battle.MaxKnockbackUnits is >= 100 and <= 2500 && o.Battle.MaxKnockbackMonsterUnits is >= 100 and <= 2500,
                "Game:Battle:MaxKnockbackUnits and MaxKnockbackMonsterUnits must be between 100 and 2500")
            .Validate(o => o.Battle.AttackAbuseMargin >= 0, "Game:Battle:AttackAbuseMargin cannot be negative")
            .Validate(o => o.Battle is { ManaBurnPercent: >= 0, KillRecoverPercent: >= 0, HitSpRecover: >= 0, ReflectPercent: >= 0 }, "Game:Battle:ManaBurnPercent, KillRecoverPercent, HitSpRecover and ReflectPercent cannot be negative")
            .Validate(o => o.Battle is { MonsterEffectChancePercent: >= 0 and <= 1000, MonsterSpDrainPercent: >= 0, MonsterHelpersPerFight: >= 0 }, "Game:Battle:MonsterEffectChancePercent must be between 0 and 1000, MonsterSpDrainPercent and MonsterHelpersPerFight cannot be negative")
            .Validate(o => o.Battle is { MonsterStunRestSeconds: >= 0 and <= 60 }, "Game:Battle:MonsterStunRestSeconds must be between 0 and 60")
            .Validate(o => o.Battle.FastAttacksToKick >= 0, "Game:Battle:FastAttacksToKick cannot be negative")
            .Validate(o => o.Battle is { BerserkDamageTakenPercent: >= 0 and <= 200, FearPercent: >= 0 and <= 80 }, "Game:Battle:BerserkDamageTakenPercent is 0 to 200 and FearPercent 0 to 80")
            .Validate(o => o.Battle.HitBudgetSwings is >= 0 and <= 1000 && o.Battle.HitBudgetMarginPercent is >= 0 and <= 1000,
                "Game:Battle:HitBudgetSwings and HitBudgetMarginPercent must be between 0 and 1000")
            .Validate(o => o.Chat.FloodLinesPerWindow >= 0 && o.Chat.CommandsPerWindow >= 0 && o.Chat.ShoutCooldownSeconds >= 0 &&
                           o.Chat.ShoutMinLevel >= 0,
                "Game:Chat:FloodLinesPerWindow, CommandsPerWindow, ShoutCooldownSeconds and ShoutMinLevel cannot be negative")
            .Validate(o => Enum.IsDefined(o.Chat.FloodAction), "Game:Chat:FloodAction is Disconnect or Drop")
            .Validate(o => o.Chat.WhispersPerBurst >= 0 && o.Chat.WhisperBurstSeconds > 0 &&
                           Enum.IsDefined(o.Chat.WhisperFloodAction),
                "Game:Chat:WhispersPerBurst cannot be negative, WhisperBurstSeconds must be above 0 and " +
                "WhisperFloodAction is Disconnect or Drop")
            .Validate(o => o.Chat.WindowSeconds > 0 && o.Chat.DroppedMessagesToKick > 0,
                "Game:Chat:WindowSeconds and Game:Chat:DroppedMessagesToKick must be above 0")
            .Validate(o => o.Market.HoldSecondsIsValid, MarketOptions.HoldSecondsError)
            .Validate(o => o.Market.GuardsAreValid, MarketOptions.GuardsError)
            .Validate(o => o.YangUnitWaitIsValid, GameOptions.YangUnitWaitError)
            .Validate(o => o.GuildLand.MaxDecorationsIsValid, $"Game:GuildLand:MaxDecorations must be between 0 and {GuildLandOptions.MostDecorations}")
            .Validate(o => o.GuildLand.IdleDaysIsValid, $"Game:GuildLand:IdleDays must be between 0 and {GuildLandOptions.MostIdleDays}")
            .Validate(o => o.GuildLand.AlchemistChangeYangIsValid, "Game:GuildLand:AlchemistChangeYang must be at most 2147483647")
            .Validate(o => o.Horse.IsValid, HorseOptions.Error)
            .Validate(o => o.Stamina.IsValid, StaminaOptions.Error)
            .Validate(o => o.Marriage.IsValid, Marriages.MarriageOptions.Error)
            .Validate(o => o.KingdomWar.IsValid, KingdomWar.KingdomWarOptions.Error)
            .Validate(o => o.Quiz.IsValid, Quiz.QuizOptions.Error)
            .Validate(o => o.MonsterSkills.IsValid, MonsterSkillsOptions.Error)
            // a fee nobody can hold could never be paid, and the charge works it out as an int
            .Validate(o => o.Guild.CreateFee < YangLimit.Max, $"Game:Guild:CreateFee must be below {YangLimit.Max} (the most yang a character holds)")
            .Validate(o => o.Quests.SameMonsterIsValid, QuestOptions.SameMonsterError)
            .Validate(o => o.Quests.PlacesAreValid, QuestOptions.PlacesError)
            .Validate(o => o.Quests.Limits.LastingBonusesAreValid, QuestLimits.LastingBonusesError)
            .Validate(o => o.Quests.Limits.TimedBonusesAreValid, QuestLimits.TimedBonusesError)
            .Validate(o => o.Quests.LettersAreValid, QuestOptions.LettersError)
            .Validate(o => o.Quests.DailyResetIsValid, QuestOptions.DailyResetError)
            .ValidateOnStart();
        services.AddSingleton<BattleSettings>();
        services.AddSingleton(provider => Pallasite.Game.Channels.ChannelInfo.From(
            provider.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>(),
            provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<GameOptions>>().Value.Channels));
        services.AddSingleton(provider => new Pallasite.Game.Channels.ChannelState(provider.GetRequiredService<Pallasite.Game.Channels.ChannelInfo>()));
        return services;
    }

    public static IServiceCollection AddGameServices(this IServiceCollection services)
    {
        services.AddPacketProvider<GamePacketLocationProvider>(HostingOptions.MODE_GAME);
        services.Scan(scan =>
        {
            scan.FromAssemblyOf<GameServer>()
                .AddClasses(classes => classes.AssignableTo<IPacketHandler>())
                .AsImplementedInterfaces()
                .WithScopedLifetime();
        });
        services.AddGameDatabase();
        services.AddSingleton<Pallasite.Game.Features.ScoreWrites>();
        services.AddHostedService(provider => provider.GetRequiredService<Pallasite.Game.Features.ScoreWrites>()); // registered before the game server: it stops after it
        services.AddSingleton<TickStats>();
        services.AddSingleton(provider => new Management.ManagementTickQueue(
            int.TryParse(provider.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["Management:Commands:MaxPerTick"], out var n) && n > 0 ? n : 4));
        services.AddSingleton<Management.ManagementCommandService>();
        services.AddHostedService(provider => provider.GetRequiredService<Management.ManagementCommandService>());
        services.AddHostedService<Pallasite.Game.Channels.ChannelEntryWatch>();
        services.AddSingleton<Pallasite.Game.Channels.MapClaims>();
        services.AddHostedService(provider => provider.GetRequiredService<Pallasite.Game.Channels.MapClaims>());
        services.AddSingleton<Pallasite.Game.Channels.ChannelBoard>();
        services.AddHostedService(provider => provider.GetRequiredService<Pallasite.Game.Channels.ChannelBoard>());
        services.AddManagement();
        services.AddSingleton<IManagementModule, GameManagementModule>();
        services.AddGameCaching();
        services.AddGameCommands();
        services.AddPallasiteDatabase(HostingOptions.MODE_GAME);
        services.AddOptions<AuthOptions>().BindOptions("Auth");
        services.AddGameOptions();
        services.AddOptions<HostingOptions>(HostingOptions.MODE_GAME).BindOptions("Hosting")
            .ConfigureCipher(HostingOptions.MODE_GAME)
            .Validate(o => HostingOptions.IsAddress(o.IpAddress), HostingOptions.IpAddressError)
            .Validate(o => HostingOptions.IsAddress(o.AdvertisedIpAddress), HostingOptions.AdvertisedIpAddressError)
            .Validate(o => o.LoginLimitsAreValid, HostingOptions.LoginLimitsError)
            .Validate(o => o.MaxQueuedSendBytesIsValid, HostingOptions.MaxQueuedSendBytesError).ValidateOnStart();
        // the calls to the auth server: the check of a delete code (Single replaces it with the auth server's own, in process)
        services.AddHttpClient<IDeleteCodeChecker, HttpDeleteCodeChecker>((provider, http) =>
        {
            http.BaseAddress = new Uri(provider.GetRequiredService<IOptions<AuthOptions>>().Value.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(5);
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false }); // the credential goes nowhere else
        // the sanctions are the auth server's: the same credential, and in one process (Single) the service itself
        services.AddHttpClient<ISanctionService, HttpSanctionService>((provider, http) =>
        {
            http.BaseAddress = new Uri(provider.GetRequiredService<IOptions<AuthOptions>>().Value.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(5);
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddHttpClient<IAccountLanguageWriter, HttpAccountLanguageWriter>((provider, http) =>
        {
            http.BaseAddress = new Uri(provider.GetRequiredService<IOptions<AuthOptions>>().Value.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(5);
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddScoped<RankedSanctions>();
        services.AddScoped<IStaffAccounts, GameStaffAccounts>();
        services.AddHostedService<StaffAccountsPublisher>();
        services.AddSingleton<INpcTranslationManager, NpcTranslationManager>();
        services.AddSingleton<IPartyManager, PartyManager>();
        services.AddSingleton<PartyRequests>();
        services.AddSingleton<GameEventManager>(); // the shops' NPC events of this host
        services.AddSingleton(PartyFinding.PartyFinderHost.Create);
        services.AddSingleton<GuildWars.GuildWarManager>();
        services.AddSingleton<GuildWars.IGuildWarRules>(p => p.GetRequiredService<GuildWars.GuildWarManager>());
        services.AddSingleton<ILoadable>(p => p.GetRequiredService<GuildWars.GuildWarManager>());
        services.AddSingleton<Pallasite.Game.Matches.MatchRegistry>();
        services.AddSingleton<Pallasite.Game.Matches.IMatches>(p => p.GetRequiredService<Pallasite.Game.Matches.MatchRegistry>());
        services.AddSingleton<Pallasite.Game.Matches.IMatchHost, Pallasite.Game.Matches.WorldMatchHost>();
        services.AddSingleton<Pallasite.Game.Matches.MatchManager>(p => new Pallasite.Game.Matches.MatchManager(
            p.GetRequiredService<Pallasite.Game.Matches.MatchRegistry>(), p.GetRequiredService<Pallasite.Game.Matches.IMatchHost>(), null,
            p.GetService<Microsoft.Extensions.Logging.ILogger<Pallasite.Game.Matches.MatchManager>>()));
        services.AddSingleton<Pallasite.Game.Matches.ArenaService>();
        services.AddSingleton<Pallasite.API.Features.IArenaMatches>(p => p.GetRequiredService<Pallasite.Game.Matches.ArenaService>());
        services.AddSingleton<PvpManager>();
        services.AddSingleton<GuildSync>();
        services.AddSingleton<IGuildSync>(provider => provider.GetRequiredService<GuildSync>());
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<GuildSync>());
        services.AddSingleton<Pallasite.Game.Dungeons.DungeonManager>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<Pallasite.Game.Dungeons.DungeonManager>());
        services.AddSingleton<Pallasite.Game.World.IOnlyCopied>(provider => provider.GetRequiredService<Pallasite.Game.Dungeons.DungeonManager>());
        services.AddSingleton<Pallasite.Game.Dungeons.IDungeonGuards>(provider => provider.GetRequiredService<Pallasite.Game.Dungeons.DungeonManager>());
        services.AddSingleton<Jewellery.JewelleryOres>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<Jewellery.JewelleryOres>());
        services.AddSingleton<Mining.MiningService>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<Mining.MiningService>());
        services.AddSingleton<Brewing.BrewingService>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<Brewing.BrewingService>());
        services.AddSingleton<Alchemist.AlchemistService>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<Alchemist.AlchemistService>());
        services.AddSingleton<Fishing.FishingService>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<Fishing.FishingService>());
        services.AddSingleton<Teleporters.TeleporterManager>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<Teleporters.TeleporterManager>());
        services.AddSingleton<Friends.FriendsManager>();
        services.AddSingleton<Marriages.MarriageService>();
        services.AddSingleton<Lands.LandService>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<Lands.LandService>());
        services.AddSingleton<KingdomWar.KingdomWarService>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<KingdomWar.KingdomWarService>());
        services.AddSingleton<Quiz.QuizService>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<Quiz.QuizService>());
        services.AddSingleton<Market.MarketIndex>();
        services.AddSingleton<Market.MarketService>();
        // the market's database work runs on the pool: a request starts on the tick (the first wait of a provider, and the rows into objects, would too)
        services.Replace(ServiceDescriptor.Scoped<Pallasite.Game.Persistence.IMarketRepository>(provider => new Market.PooledMarketRepository(provider.GetRequiredService<Pallasite.Game.Persistence.MarketRepository>())));
        services.AddSingleton<Quest.QuestBinding>();
        services.AddHostedService<Market.MarketEndJob>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<Friends.FriendsManager>());
        services.AddSingleton<EventSystem>();
        services.AddSingleton(provider => new Pallasite.Game.Quest.DailyReset(provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<GameOptions>>().Value.Quests));
        services.AddSingleton<Pallasite.Game.Quest.QuestTimers>();
        services.AddSingleton<SimulationThread>();
        services.AddSingleton<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor, Database.DatabaseOffTheTick>(); // SQLite must not hold the tick
        services.AddSingleton<Features.GameEvents>();
        services.AddSingleton<Features.FeatureHost>();
        services.AddSingleton<IGameTimers, Features.GameTimers>();
        services.AddSingleton<TickPacketHandlers>();
        // the game's dice (drops, damage, mob AI, spawns): crypto backed, thread safe and allocation free, as the
        // static CoreRandom calls it replaces; tests register a seeded Random before this (S1-81)
        services.TryAddSingleton<Random>(SecureRandom.Instance);
        services.AddLoadable<IAnimationManager, AnimationManager>();
        services.AddLoadable<IChatManager, ChatManager>();
        services.AddSingleton<WhisperRelay>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<WhisperRelay>());
        services.AddLoadable<IItemManager, ItemManager>();
        services.AddLoadable<IMonsterManager, MonsterManager>();
        services.AddLoadable<IExperienceManager, ExperienceManager>();
        services.AddLoadable<ItemAttributeTables, ItemAttributeTables>();
        services.TryAddSingleton<CreationBonuses>();
        services.AddLoadable<RefineTables, RefineTables>();
        services.AddLoadable<ComboSpeeds, ComboSpeeds>();
        // the skill options are a part of Game:Skills: without this the container hands out an unbound default to whoever asks for IOptions<SkillsOptions>
        services.AddSingleton<Microsoft.Extensions.Options.IOptions<SkillsOptions>>(provider =>
            Microsoft.Extensions.Options.Options.Create(provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<GameOptions>>().Value.Skills));
        services.AddLoadable<Skills.SkillMotions, Skills.SkillMotions>();
        services.AddLoadable<Skills.WardAndBoostNumbers, Skills.WardAndBoostNumbers>();
        services.AddLoadable<IQuestManager, QuestManager>();
        services.AddSingleton<ServerFlags>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<ServerFlags>());
        services.AddSingleton<QuestTexts>();
        services.AddSingleton<ILoadable>(provider => provider.GetRequiredService<QuestTexts>());
        services.AddSingleton<Periods.EventPeriods>();
        services.AddSingleton<Pallasite.API.Features.IEventPeriods>(provider => provider.GetRequiredService<Periods.EventPeriods>());
        services.AddLoadable<IDropProvider, DropProvider>();
        services.AddLoadable<SpecialItemGroups, SpecialItemGroups>();
        services.AddLoadable<INpcShopProvider, TsvShopProvider>();
        services.AddLoadable<ISkillManager, SkillManager>();
        services.AddLoadable<IWorld, World.World>();
        services.AddSingleton<ILoadable, SessionManager>();
        services.AddLoadable<IGuildExperienceManager, GuildExperienceManager>();
        services.AddSingleton<IParserService, ParserService>();
        services.AddSingleton<ISpawnGroupProvider, SpawnGroupProvider>();
        services.AddSingleton<ISpawnPointProvider, SpawnPointProvider>();
        services.AddSingleton<IMapAttributeProvider, MapAttributeProvider>();
        services.AddSingleton<IJobManager, JobManager>();
        services.AddSingleton<IStructuredFileProvider, StructuredFileProvider>();
        services.AddSingleton<IAtlasProvider, AtlasProvider>();
        services.AddScoped<IGuildManager, GuildManager>();
        services.AddSingleton<Marks.MarkService>();
        services.AddScoped<IPlayerFactory, PlayerFactory>();
        services.AddScoped<IPlayerManager, PlayerManager>();

        return services;
    }
}