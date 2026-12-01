using System;
using System.Collections.Generic;
using AbilityKit.EnvironmentModel;
using Xunit;

namespace AbilityKit.Environment.Tests;

/// <summary>
/// 以「一个项目如何消费这套机制」的方式演示：测试声明一套 MOBA 风格的 taxonomy（关注点 + 取值域）并据此组合 Profile，
/// 覆盖组合、校验、原语承载与展开，以及 binder 边界。框架代码不含任何 MOBA 专属内容——taxonomy 与展开映射都是测试里的数据。
/// </summary>
public sealed class EnvironmentProfileCatalogTests
{
    private static EnvironmentProfileCatalog BuildTaxonomy()
    {
        return new EnvironmentProfileCatalog()
            .AddConcern(new EnvironmentConcern("unit-class", new[] { "hero", "minion", "jungle", "summon", "neutral" }, "单位类别"))
            .AddConcern(new EnvironmentConcern("target-shape", new[] { "single", "group", "structure", "none" }, "目标形态"))
            .AddConcern(new EnvironmentConcern("geometry", new[] { "open", "walled", "obstacle", "destructible" }, "场景几何"))
            .AddConcern(new EnvironmentConcern("state", new[] { "full", "wounded", "armored", "cc-immune" }, "状态挂载"));
    }

    [Fact]
    public void ComposeGroups_组间叠加_ResolvesToFlatSelections()
    {
        var catalog = BuildTaxonomy();
        catalog.AddProfile(new EnvironmentProfile
        {
            Id = "jungle-camp",
            Selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["unit-class"] = "jungle",
                ["target-shape"] = "group",
                ["geometry"] = "walled",
                ["state"] = "full",
            },
        });

        Assert.True(catalog.TryResolve("jungle-camp", out var resolved));
        Assert.Equal("jungle", resolved.Selections["unit-class"]);
        Assert.Equal("group", resolved.Selections["target-shape"]);
        Assert.Equal("walled", resolved.Selections["geometry"]);
        Assert.Equal("full", resolved.Selections["state"]);
    }

    [Fact]
    public void BaseProfile_MergesFirst_AndDerivedWins()
    {
        var catalog = BuildTaxonomy();
        catalog
            .AddProfile(new EnvironmentProfile
            {
                Id = "training-ground",
                Selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["geometry"] = "open",
                    ["state"] = "full",
                },
            })
            .AddProfile(new EnvironmentProfile
            {
                Id = "jungle-camp",
                BaseProfileId = "training-ground",
                Selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["unit-class"] = "jungle",
                    ["geometry"] = "walled", // 覆盖 base
                },
            });

        Assert.True(catalog.TryResolve("jungle-camp", out var resolved));
        Assert.Equal("walled", resolved.Selections["geometry"]);
        Assert.Equal("full", resolved.Selections["state"]);       // 继承
        Assert.Equal("jungle", resolved.Selections["unit-class"]);
    }

    [Fact]
    public void Profile_CarriesExplicitPrimitives_ResolvedContainsThem()
    {
        var catalog = BuildTaxonomy();
        var spawn = new SpawnPrimitive
        {
            EntityKind = "jungle_warrior",
            Alias = "j1",
            Count = 3,
            Components = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["hp"] = "5000" },
        };
        catalog.AddProfile(new EnvironmentProfile { Id = "camp", Primitives = new EnvironmentPrimitive[] { spawn } });

        Assert.True(catalog.TryResolve("camp", out var resolved));
        Assert.Single(resolved.Primitives);
        Assert.Same(spawn, resolved.Primitives[0]);
    }

    [Fact]
    public void Resolve_WithExpander_ExpandsSelectionsIntoPrimitives()
    {
        var catalog = BuildTaxonomy();
        catalog.AddProfile(new EnvironmentProfile
        {
            Id = "jungle-camp",
            Selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["unit-class"] = "jungle" },
        });

        var expander = new JungleExpander();
        Assert.True(catalog.TryResolve("jungle-camp", expander, out var resolved));

        Assert.Contains(resolved.Primitives, p => p is SpawnPrimitive s && s.EntityKind == "jungle_warrior" && s.Count == 3);
    }

    [Fact]
    public void BaseProfile_PrimitivesAreMerged()
    {
        var catalog = BuildTaxonomy();
        catalog
            .AddProfile(new EnvironmentProfile
            {
                Id = "base",
                Primitives = new EnvironmentPrimitive[] { new ObstaclePrimitive { Shape = "box", Size = new EnvironmentVector3(2, 2, 2) } },
            })
            .AddProfile(new EnvironmentProfile
            {
                Id = "derived",
                BaseProfileId = "base",
                Primitives = new EnvironmentPrimitive[] { new SpawnPrimitive { EntityKind = "jungle_warrior" } },
            });

        Assert.True(catalog.TryResolve("derived", out var resolved));
        Assert.Equal(2, resolved.Primitives.Count);
        Assert.IsType<ObstaclePrimitive>(resolved.Primitives[0]); // base 在前
        Assert.IsType<SpawnPrimitive>(resolved.Primitives[1]);
    }

    [Fact]
    public void Validate_reports_null_collections_without_stopping_at_the_first_profile()
    {
        var catalog = new EnvironmentProfileCatalog()
            .AddConcern(new EnvironmentConcern { Id = "missing-domain", Values = null! })
            .AddProfile(new EnvironmentProfile
            {
                Id = "broken",
                Selections = null!,
                Parameters = null!,
                Primitives = null!,
            })
            .AddProfile(new EnvironmentProfile
            {
                Id = "uses-domain",
                Selections = new Dictionary<string, string> { ["missing-domain"] = "value" },
            });

        var errors = catalog.Validate();

        Assert.Contains(errors, error => error.Contains("missing-domain") && error.Contains("value domain"));
        Assert.Contains(errors, error => error.Contains("broken") && error.Contains("selections"));
        Assert.Contains(errors, error => error.Contains("broken") && error.Contains("parameters"));
        Assert.Contains(errors, error => error.Contains("broken") && error.Contains("primitives"));
        Assert.Throws<InvalidOperationException>(catalog.ThrowIfInvalid);
    }

    [Fact]
    public void Validate_reports_duplicate_keys_within_one_layer_but_allows_inherited_overrides()
    {
        var catalog = BuildTaxonomy()
            .AddProfile(new EnvironmentProfile
            {
                Id = "foundation",
                Selections = new Dictionary<string, string> { ["geometry"] = "open" },
                Parameters = new Dictionary<string, string> { ["level"] = "1" },
            })
            .AddProfile(new EnvironmentProfile
            {
                Id = "override",
                BaseProfileId = "foundation",
                Selections = new Dictionary<string, string> { ["GEOMETRY"] = "walled" },
                Parameters = new Dictionary<string, string> { ["LEVEL"] = "2" },
            });

        Assert.Empty(catalog.Validate());
        Assert.True(catalog.TryResolve("override", out var resolved));
        Assert.Equal("walled", resolved.Selections["geometry"]);
        Assert.Equal("2", resolved.Parameters["level"]);

        catalog.AddProfile(new EnvironmentProfile
        {
            Id = "ambiguous",
            Selections = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["geometry"] = "open", ["GEOMETRY"] = "walled",
            },
            Parameters = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["level"] = "1", ["LEVEL"] = "2",
            },
        });

        var errors = catalog.Validate();

        Assert.Contains(errors, error => error.Contains("ambiguous") && error.Contains("duplicate selection"));
        Assert.Contains(errors, error => error.Contains("ambiguous") && error.Contains("duplicate parameter"));
    }

    [Fact]
    public void Validate_ValueOutsideDomain_ReportsError()
    {
        var catalog = BuildTaxonomy();
        catalog.AddProfile(new EnvironmentProfile
        {
            Id = "bad",
            Selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["unit-class"] = "dragon" },
        });

        Assert.Contains(catalog.Validate(), e => e.Contains("outside concern 'unit-class'"));
    }

    [Fact]
    public void Validate_UnknownConcern_ReportsError()
    {
        var catalog = BuildTaxonomy();
        catalog.AddProfile(new EnvironmentProfile
        {
            Id = "bad",
            Selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["weather"] = "rain" },
        });

        Assert.Contains(catalog.Validate(), e => e.Contains("unknown concern 'weather'"));
    }

    [Fact]
    public void Validate_MissingBaseProfile_ReportsError()
    {
        var catalog = BuildTaxonomy();
        catalog.AddProfile(new EnvironmentProfile { Id = "orphan", BaseProfileId = "nope" });

        Assert.Contains(catalog.Validate(), e => e.Contains("base 'nope' was not found"));
    }

    [Fact]
    public void Validate_BaseCycle_ReportsError()
    {
        var catalog = BuildTaxonomy();
        catalog
            .AddProfile(new EnvironmentProfile { Id = "a", BaseProfileId = "b" })
            .AddProfile(new EnvironmentProfile { Id = "b", BaseProfileId = "a" });

        Assert.Contains(catalog.Validate(), e => e.Contains("cycle"));
    }

    [Fact]
    public void Resolve_DeepInheritance_PreservesMergeOrderWithoutRecursion()
    {
        const int depth = 30_000;
        var basePrimitive = new SpawnPrimitive { EntityKind = "base-unit" };
        var derivedPrimitive = new SpawnPrimitive { EntityKind = "derived-unit" };
        var catalog = BuildTaxonomy().AddProfile(new EnvironmentProfile
        {
            Id = "profile-0",
            Selections = new Dictionary<string, string> { ["geometry"] = "open", ["state"] = "full" },
            Parameters = new Dictionary<string, string> { ["difficulty"] = "easy" },
            Primitives = new EnvironmentPrimitive[] { basePrimitive },
        });
        for (var level = 1; level < depth; level++)
            catalog.AddProfile(new EnvironmentProfile { Id = $"profile-{level}", BaseProfileId = $"PROFILE-{level - 1}" });
        catalog.AddProfile(new EnvironmentProfile
        {
            Id = "deepest",
            BaseProfileId = $"profile-{depth - 1}",
            Selections = new Dictionary<string, string> { ["GEOMETRY"] = "walled", ["unit-class"] = "jungle" },
            Parameters = new Dictionary<string, string> { ["DIFFICULTY"] = "hard" },
            Primitives = new EnvironmentPrimitive[] { derivedPrimitive },
        });

        Assert.Empty(catalog.Validate());
        Assert.True(catalog.TryResolve("DEEPEST", new JungleExpander(), out var resolved));
        Assert.Equal("walled", resolved.Selections["geometry"]);
        Assert.Equal("full", resolved.Selections["state"]);
        Assert.Equal("hard", resolved.Parameters["difficulty"]);
        Assert.Collection(resolved.Primitives,
            primitive => Assert.Same(basePrimitive, primitive),
            primitive => Assert.Same(derivedPrimitive, primitive),
            primitive => Assert.Equal("jungle_warrior", Assert.IsType<SpawnPrimitive>(primitive).EntityKind));
    }

    [Fact]
    public void Validate_SharedAncestors_DistinguishesMissingBaseFromCycle()
    {
        var catalog = new EnvironmentProfileCatalog()
            .AddProfile(new EnvironmentProfile { Id = "base" })
            .AddProfile(new EnvironmentProfile { Id = "left", BaseProfileId = "base" })
            .AddProfile(new EnvironmentProfile { Id = "right", BaseProfileId = "BASE" })
            .AddProfile(new EnvironmentProfile { Id = "dangling-child", BaseProfileId = "DANGLING" })
            .AddProfile(new EnvironmentProfile { Id = "dangling", BaseProfileId = "absent" })
            .AddProfile(new EnvironmentProfile { Id = "cycle-entry", BaseProfileId = "one" })
            .AddProfile(new EnvironmentProfile { Id = "one", BaseProfileId = "two" })
            .AddProfile(new EnvironmentProfile { Id = "two", BaseProfileId = "ONE" });

        Assert.Collection(catalog.Validate(),
            error => Assert.Equal("profile 'dangling' base 'absent' was not found", error),
            error => Assert.Equal("profile 'cycle-entry' participates in a base-profile cycle", error));
        Assert.True(catalog.TryResolve("right", out _));
        Assert.False(catalog.TryResolve("cycle-entry", out var cyclic));
        Assert.Null(cyclic);
        Assert.False(catalog.TryResolve("dangling-child", out var dangling));
        Assert.Null(dangling);

        catalog.AddProfile(new EnvironmentProfile { Id = "absent", BaseProfileId = "cycle-entry" });
        Assert.Equal("profile 'dangling-child' participates in a base-profile cycle", Assert.Single(catalog.Validate()));
    }

    [Fact]
    public void Validate_ReportsEachIndependentCycleOnce()
    {
        var catalog = new EnvironmentProfileCatalog()
            .AddProfile(new EnvironmentProfile { Id = "entry", BaseProfileId = "first" })
            .AddProfile(new EnvironmentProfile { Id = "first", BaseProfileId = "second" })
            .AddProfile(new EnvironmentProfile { Id = "second", BaseProfileId = "FIRST" })
            .AddProfile(new EnvironmentProfile { Id = "other-entry", BaseProfileId = "second" })
            .AddProfile(new EnvironmentProfile { Id = "self", BaseProfileId = "SELF" })
            .AddProfile(new EnvironmentProfile { Id = "broken", BaseProfileId = "missing" })
            .AddProfile(new EnvironmentProfile { Id = "valid" });

        var errors = catalog.Validate();

        Assert.Equal(3, errors.Count);
        Assert.Contains("profile 'broken' base 'missing' was not found", errors);
        Assert.Contains("profile 'entry' participates in a base-profile cycle", errors);
        Assert.Contains("profile 'self' participates in a base-profile cycle", errors);
        Assert.False(catalog.TryResolve("other-entry", out _));
        Assert.False(catalog.TryResolve("self", out _));
        Assert.True(catalog.TryResolve("valid", out _));
    }

    [Fact]
    public void Validate_SpawnMissingEntityKind_ReportsError()
    {
        var catalog = BuildTaxonomy();
        catalog.AddProfile(new EnvironmentProfile
        {
            Id = "bad",
            Primitives = new EnvironmentPrimitive[] { new SpawnPrimitive { Count = 1 } },
        });

        Assert.Contains(catalog.Validate(), e => e.Contains("spawn entityKind is required"));
    }

    [Fact]
    public void Validate_ModifierMissingTargetAlias_ReportsError()
    {
        var catalog = BuildTaxonomy();
        catalog.AddProfile(new EnvironmentProfile
        {
            Id = "bad",
            Primitives = new EnvironmentPrimitive[] { new ModifierPrimitive { Operation = "add", Value = "20" } },
        });

        Assert.Contains(catalog.Validate(), e => e.Contains("modifier targetAlias is required"));
    }

    [Fact]
    public void Resolve_UnknownProfile_ReturnsFalse()
    {
        Assert.False(BuildTaxonomy().TryResolve("missing", out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Lookup_EmptyIds_ReturnFalseWithNoResult(string? id)
    {
        var catalog = BuildTaxonomy();

        Assert.False(catalog.TryGetConcern(id!, out var concern));
        Assert.Null(concern);
        Assert.False(catalog.TryResolve(id!, out var resolved));
        Assert.Null(resolved);
    }

    [Theory]
    [InlineData("selections")]
    [InlineData("parameters")]
    [InlineData("primitives")]
    public void Resolve_NullCollectionInBase_RejectsBeforeInvokingExpander(string missingCollection)
    {
        var catalog = BuildTaxonomy()
            .AddProfile(new EnvironmentProfile
            {
                Id = "broken",
                Selections = missingCollection == "selections" ? null! : new Dictionary<string, string>(),
                Parameters = missingCollection == "parameters" ? null! : new Dictionary<string, string>(),
                Primitives = missingCollection == "primitives" ? null! : Array.Empty<EnvironmentPrimitive>(),
            })
            .AddProfile(new EnvironmentProfile
            {
                Id = "derived",
                BaseProfileId = "broken",
                Selections = new Dictionary<string, string> { ["geometry"] = "open" },
            });
        var expander = new NullOutputExpander(true);

        Assert.False(catalog.TryResolve("derived", expander, out var resolved));
        Assert.Null(resolved);
        Assert.Equal(0, expander.Calls);
        Assert.Contains(catalog.Validate(), error => error.Contains("broken") && error.Contains(missingCollection));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resolve_NullExpansionOutput_RejectsOnlyWhenReportedAsSuccess(bool expanded)
    {
        var catalog = BuildTaxonomy().AddProfile(new EnvironmentProfile
        {
            Id = "profile",
            Selections = new Dictionary<string, string> { ["geometry"] = "open" },
            Primitives = new[] { new SpawnPrimitive { EntityKind = "fixture" } },
        });
        var expander = new NullOutputExpander(expanded);

        Assert.Equal(!expanded, catalog.TryResolve("profile", expander, out var resolved));
        Assert.Equal(1, expander.Calls);
        if (expanded)
            Assert.Null(resolved);
        else
            Assert.Single(resolved.Primitives);
    }

    [Fact]
    public void Binder_ReceivesFlatResolvedProfile()
    {
        var catalog = BuildTaxonomy();
        catalog.AddProfile(new EnvironmentProfile
        {
            Id = "jungle-camp",
            Selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["unit-class"] = "jungle" },
        });

        var binder = new RecordingBinder();
        Assert.True(catalog.TryResolve("jungle-camp", out var resolved));
        binder.Bind(in resolved);

        Assert.NotNull(binder.Last);
        Assert.Equal("jungle-camp", binder.Last!.ProfileId);
        Assert.Equal("jungle", binder.Last.Selections["unit-class"]);
    }

    [Fact]
    public void Binder_ReturnsHandlesByAlias()
    {
        var catalog = BuildTaxonomy();
        catalog.AddProfile(new EnvironmentProfile
        {
            Id = "camp",
            Primitives = new EnvironmentPrimitive[]
            {
                new SpawnPrimitive { EntityKind = "jungle_warrior", Alias = "j1" },
                new SpawnPrimitive { EntityKind = "jungle_elite", Alias = "elite" },
            },
        });

        Assert.True(catalog.TryResolve("camp", out var resolved));
        var binder = new HandleBinder();
        var result = binder.Bind(in resolved);

        Assert.True(result.TryGetHandle("j1", out var j1));
        Assert.True(result.TryGetHandle("elite", out var elite));
        Assert.NotEqual(j1, elite);
        Assert.False(result.TryGetHandle("missing", out _));
    }

    /// <summary>项目侧的「常用组 → 原语」展开：unit-class:jungle → 3 个野怪生成原语。</summary>
    private sealed class JungleExpander : IEnvironmentGroupExpander
    {
        public bool TryExpand(string concernId, string value, out IReadOnlyList<EnvironmentPrimitive> primitives)
        {
            if (string.Equals(concernId, "unit-class", StringComparison.OrdinalIgnoreCase)
                && string.Equals(value, "jungle", StringComparison.OrdinalIgnoreCase))
            {
                primitives = new[]
                {
                    new SpawnPrimitive
                    {
                        EntityKind = "jungle_warrior",
                        Alias = "j1",
                        Count = 3,
                        Tags = new[] { "jungle" },
                    },
                };
                return true;
            }
            primitives = Array.Empty<EnvironmentPrimitive>();
            return false;
        }
    }

    private sealed class NullOutputExpander : IEnvironmentGroupExpander
    {
        private readonly bool _succeeds;

        public NullOutputExpander(bool succeeds) => _succeeds = succeeds;

        public int Calls { get; private set; }

        public bool TryExpand(string concernId, string value, out IReadOnlyList<EnvironmentPrimitive> primitives)
        {
            Calls++;
            primitives = null!;
            return _succeeds;
        }
    }

    private sealed class RecordingBinder : IEnvironmentProfileBinder<int>
    {
        public ResolvedEnvironmentProfile? Last { get; private set; }
        public EnvironmentBindResult<int> Bind(in ResolvedEnvironmentProfile profile)
        {
            Last = profile;
            return new EnvironmentBindResult<int>();
        }
    }

    private sealed class HandleBinder : IEnvironmentProfileBinder<int>
    {
        public EnvironmentBindResult<int> Bind(in ResolvedEnvironmentProfile profile)
        {
            var handles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var nextId = 1000;
            foreach (var primitive in profile.Primitives)
            {
                if (primitive is SpawnPrimitive spawn && !string.IsNullOrEmpty(spawn.Alias))
                    handles[spawn.Alias] = nextId++;
            }
            return new EnvironmentBindResult<int>(handles);
        }
    }
}
