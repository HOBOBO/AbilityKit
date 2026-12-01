using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AbilityKit.BattleScenario
{
    /// <summary>Semantic sections shared by scene and case assets.</summary>
    public sealed class BattleScenarioSections
    {
        private List<BattleBlock> _settings = new List<BattleBlock>();
        private List<BattleBlock> _setup = new List<BattleBlock>();
        private List<BattleBlock> _timeline = new List<BattleBlock>();
        private List<BattleBlock> _assertions = new List<BattleBlock>();

        /// <summary>Case-wide execution and deterministic settings.</summary>
        public List<BattleBlock> Settings { get => _settings; set => _settings = value ?? new List<BattleBlock>(); }
        /// <summary>Static world and actor construction.</summary>
        public List<BattleBlock> Setup { get => _setup; set => _setup = value ?? new List<BattleBlock>(); }
        /// <summary>Timestamped actions and commands.</summary>
        public List<BattleBlock> Timeline { get => _timeline; set => _timeline = value ?? new List<BattleBlock>(); }
        /// <summary>Post-run project assertions.</summary>
        public List<BattleBlock> Assertions { get => _assertions; set => _assertions = value ?? new List<BattleBlock>(); }

        /// <summary>Whether any semantic section contains a block.</summary>
        public bool HasBlocks =>
            Settings.Count != 0 || Setup.Count != 0 || Timeline.Count != 0 || Assertions.Count != 0;

        /// <summary>Returns blocks in canonical compilation order.</summary>
        public List<BattleBlock> ToOrderedList()
        {
            var result = new List<BattleBlock>(
                Settings.Count + Setup.Count + Timeline.Count + Assertions.Count);
            result.AddRange(Settings);
            result.AddRange(Setup);
            result.AddRange(Timeline);
            result.AddRange(Assertions);
            return result;
        }

        /// <summary>Adds a block to the section declared by the block type.</summary>
        public void Add(BattleBlock block)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            switch (block.Section)
            {
                case BattleBlockSection.Settings:
                    Settings.Add(block);
                    break;
                case BattleBlockSection.Timeline:
                    Timeline.Add(block);
                    break;
                case BattleBlockSection.Assertion:
                    Assertions.Add(block);
                    break;
                default:
                    Setup.Add(block);
                    break;
            }
        }

        /// <summary>Classifies a flat legacy block list into semantic sections.</summary>
        public static BattleScenarioSections FromBlocks(IEnumerable<BattleBlock> blocks)
        {
            if (blocks == null) throw new ArgumentNullException(nameof(blocks));
            var sections = new BattleScenarioSections();
            foreach (var block in blocks)
                if (block != null) sections.Add(block);
            return sections;
        }
    }

    /// <summary>Named execution defaults selected by authors without adding low-level settings blocks.</summary>
    public sealed class BattleExecutionProfile
    {
        public string Id { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public int TickRate { get; set; } = 30;
        public int MaxDurationMs { get; set; } = 30_000;
        public int SettleDurationMs { get; set; } = 500;
        public string EndCondition { get; set; } = AbilityKit.Scenario.TestEndConditionKinds.TimelineComplete;
        public int DurationMs { get; set; }

        public ExecutionSettingsBlock CreateBlock() => new ExecutionSettingsBlock
        {
            TickRate = TickRate,
            MaxDurationMs = MaxDurationMs,
            SettleDurationMs = SettleDurationMs,
            EndCondition = EndCondition,
            DurationMs = DurationMs,
        };
    }

    /// <summary>Registry of execution profiles available to documents and editor UI.</summary>
    public static class BattleExecutionProfileCatalog
    {
        private static readonly Dictionary<string, BattleExecutionProfile> ProfilesById =
            new Dictionary<string, BattleExecutionProfile>(StringComparer.OrdinalIgnoreCase);

        static BattleExecutionProfileCatalog()
        {
            Register(new BattleExecutionProfile { Id = "default", DisplayName = "标准" });
            Register(new BattleExecutionProfile
            {
                Id = "extended",
                DisplayName = "长时间战斗",
                MaxDurationMs = 120_000,
                SettleDurationMs = 1_000,
            });
        }

        public static IReadOnlyCollection<BattleExecutionProfile> Profiles => ProfilesById.Values;

        public static void Register(BattleExecutionProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (string.IsNullOrWhiteSpace(profile.Id)) throw new ArgumentException("Profile id is required.", nameof(profile));
            ProfilesById[profile.Id] = profile;
        }

        public static bool TryGet(string id, out BattleExecutionProfile profile) =>
            ProfilesById.TryGetValue(string.IsNullOrWhiteSpace(id) ? "default" : id, out profile!);

        public static BattleExecutionProfile Resolve(string id)
        {
            if (TryGet(id, out var profile)) return profile;
            throw new InvalidDataException($"Unknown execution profile '{id}'.");
        }
    }

    /// <summary>
    /// Reusable static battle setup. Scene assets contain setup only; execution and timed behavior belong to cases.
    /// </summary>
    public sealed class BattleSceneDocument
    {
        private BattleScenarioSections _sections = new BattleScenarioSections();
        private List<BattleBlock> _blocks = new List<BattleBlock>();

        /// <summary>Scene asset schema version.</summary>
        public int SchemaVersion { get; set; } = 1;
        /// <summary>Stable scene identifier.</summary>
        public string SceneId { get; set; } = string.Empty;
        /// <summary>Optional author-facing name.</summary>
        public string DisplayName { get; set; } = string.Empty;
        /// <summary>Structured scene content.</summary>
        public BattleScenarioSections Sections { get => _sections; set => _sections = value ?? new BattleScenarioSections(); }

        /// <summary>Legacy flat input accepted for programmatic migration.</summary>
        public List<BattleBlock> Blocks { get => _blocks; set => _blocks = value ?? new List<BattleBlock>(); }

        /// <summary>Returns structured content, or legacy blocks when no sections are present.</summary>
        public IReadOnlyList<BattleBlock> GetOrderedBlocks() =>
            Sections.HasBlocks ? Sections.ToOrderedList() : Blocks;

        /// <summary>Json.NET compatibility hook for legacy flat documents.</summary>
        public bool ShouldSerializeBlocks() => Blocks.Count != 0 && !Sections.HasBlocks;
    }

    /// <summary>
    /// Battle case. It may reference a reusable scene or remain self-contained for legacy flows.
    /// </summary>
    public sealed class BattleScenarioDocument
    {
        private List<string> _tags = new List<string>();
        private List<BattleBlock> _authoring = new List<BattleBlock>();
        private BattleScenarioSections _sections = new BattleScenarioSections();
        private List<BattleBlock> _blocks = new List<BattleBlock>();

        /// <summary>Case asset schema version.</summary>
        public int SchemaVersion { get; set; } = 3;
        /// <summary>Stable case identifier.</summary>
        public string CaseId { get; set; } = string.Empty;
        /// <summary>Optional author-facing name.</summary>
        public string DisplayName { get; set; } = string.Empty;
        /// <summary>Optional reusable scene path or identifier.</summary>
        public string ScenarioRef { get; set; } = string.Empty;
        /// <summary>Batch and CI filter tags.</summary>
        public List<string> Tags { get => _tags; set => _tags = value ?? new List<string>(); }
        /// <summary>Author-facing intent blocks. Mutually exclusive with sections and legacy blocks.</summary>
        public List<BattleBlock> Authoring { get => _authoring; set => _authoring = value ?? new List<BattleBlock>(); }
        /// <summary>Named execution defaults; explicit settings blocks override this profile.</summary>
        public string ExecutionProfileId { get; set; } = "default";
        /// <summary>Structured case content.</summary>
        public BattleScenarioSections Sections { get => _sections; set => _sections = value ?? new BattleScenarioSections(); }

        /// <summary>Legacy flat block list retained for existing files and source compatibility.</summary>
        public List<BattleBlock> Blocks { get => _blocks; set => _blocks = value ?? new List<BattleBlock>(); }

        /// <summary>Returns structured content, or legacy blocks when no sections are present.</summary>
        public IReadOnlyList<BattleBlock> GetOrderedBlocks() =>
            Authoring.Count != 0
                ? BattleScenarioAuthoringExpander.Expand(Authoring).ToOrderedList()
                : Sections.HasBlocks ? Sections.ToOrderedList() : Blocks;

        /// <summary>Json.NET compatibility hook for legacy flat documents.</summary>
        public bool ShouldSerializeBlocks() => Blocks.Count != 0 && !Sections.HasBlocks;

        public bool ShouldSerializeAuthoring() => Authoring.Count != 0;
    }

}
