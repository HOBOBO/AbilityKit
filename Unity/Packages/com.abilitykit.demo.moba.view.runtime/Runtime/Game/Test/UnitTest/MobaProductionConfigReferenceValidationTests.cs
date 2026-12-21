using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.World.DI;
using AbilityKit.Game.Flow;
using AbilityKit.Demo.Moba.Config.BattleDemo;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Behavior;
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Testing;
using AbilityKit.Demo.Moba.View.Config;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;

namespace AbilityKit.Game.Test.UnitTest
{
    public sealed class MobaProductionConfigReferenceValidationTests
    {
        [Test]
        public void LubanBrainBinaryResources_LoadProductionBrainCatalog()
        {
            var loader = new ResourcesTextAssetLoader();
            Assert.That(loader.TryLoadBytes("luban/moba_bytes/brains.bytes", out var bytes), Is.True);
            Assert.That(bytes, Is.Not.Empty);

            var catalog = new MobaActorBrainCatalog();
            try
            {
                // The catalog grows as summon brains are added.  Validate the
                // loaded production set by its required entries instead of a
                // stale fixed count (Annie's Tibbers brain is now included).
                Assert.That(MobaActorBrainCatalogJsonLoader.Load(loader, catalog), Is.GreaterThanOrEqualTo(3));
                Assert.That(catalog.TryGet(100, out var brain), Is.True);
                Assert.That(brain.DecisionName, Is.EqualTo("generic_hero_combat_bt"));
                Assert.That(catalog.TryGet(101, out var launchBrain), Is.True);
                Assert.That(launchBrain.DecisionName, Is.EqualTo("launch_heading_combat_bt"));
                Assert.That(catalog.TryGet(30030501, out var tibbersBrain), Is.True);
                Assert.That(tibbersBrain.DecisionName, Is.EqualTo("summon_warden_bt"));
            }
            finally
            {
                catalog.Dispose();
            }
        }

        [Test]
        public void LubanBinaryResources_LoadAllProductionHeroes()
        {
            var loader = new ResourcesTextAssetLoader();
            Assert.That(loader.TryLoadBytes("luban/moba_bytes/characters.bytes", out var bytes), Is.True);
            Assert.That(bytes, Is.Not.Empty);

            var database = new MobaConfigDatabase(textAssetLoader: loader);
            new LubanGroupsMobaConfigLoadProfile(loader).Load(database);
            for (var heroId = 1001; heroId <= 1006; heroId++)
            {
                Assert.That(database.GetCharacter(heroId), Is.Not.Null, $"hero {heroId}");
            }
        }

        [Test]
        public void LubanConfigGroups_FrozenContentDescriptionReuseComparison()
        {
            var assets = new FrozenConfigSources(new ResourcesTextAssetLoader());
            var tables = MobaRuntimeConfigTableRegistry.Tables.Select(table => table.FilePath).ToArray();
            var baseline = Load(reuse: false).Database;
            assets.Seal();
            var primed = Load(reuse: true);
            Assert.That(primed.Hits, Is.Zero);
            Assert.That(assets.Descriptions.Count, Is.GreaterThan(0));

            for (var pair = 0; pair < 4; pair++)
            {
                var first = Load(reuse: pair % 2 != 0);
                var second = Load(reuse: pair % 2 == 0);
                var cold = pair % 2 == 0 ? first : second;
                var warm = pair % 2 == 0 ? second : first;
                Assert.That(cold.Hits, Is.Zero);
                Assert.That(warm.Hits, Is.EqualTo(assets.Descriptions.Count));
                Assert.That(warm.Database, Is.Not.SameAs(cold.Database));
                for (var heroId = 1001; heroId <= 1006; heroId++)
                {
                    var expected = baseline.GetCharacter(heroId);
                    var actual = warm.Database.GetCharacter(heroId);
                    Assert.That(actual, Is.Not.SameAs(cold.Database.GetCharacter(heroId)));
                    Assert.That(actual.SkillIds, Is.Not.SameAs(cold.Database.GetCharacter(heroId).SkillIds));
                    Assert.That(actual.SkillIds, Is.EqualTo(expected.SkillIds));
                    Assert.That(actual.PassiveSkillIds, Is.EqualTo(expected.PassiveSkillIds));
                    Assert.That(actual.AttributeTemplateId, Is.EqualTo(expected.AttributeTemplateId));
                }
                TestContext.WriteLine(FormattableString.Invariant(
                    $"pair={pair + 1} order={(pair % 2 == 0 ? "AB" : "BA")} cold_ms={cold.Ms:F3} warm_ms={warm.Ms:F3} hits={warm.Hits}"));
            }

            Assert.Throws<InvalidOperationException>(() => assets.TryLoadText("uncaptured-config", out _));
            var differentSources = new FrozenConfigSources(new ResourcesTextAssetLoader());
            Assert.That(differentSources.Descriptions, Is.Empty);

            (MobaConfigDatabase Database, double Ms, int Hits) Load(bool reuse)
            {
                var timer = Stopwatch.StartNew();
                var groups = MobaLubanConfigGroups.Create(assets, tables).ToArray();
                DescriptionTrial deserializer = null;
                if (reuse)
                {
                    var binaryGroup = Array.FindIndex(groups, group => group.Deserializer is MobaLubanBinaryGroupDeserializer);
                    Assert.That(binaryGroup, Is.GreaterThanOrEqualTo(0));
                    var group = groups[binaryGroup];
                    Assert.That(group.Tables.Select(table => table.DtoType).Distinct().Count(), Is.EqualTo(group.Tables.Count));
                    deserializer = new DescriptionTrial((MobaLubanBinaryGroupDeserializer)group.Deserializer, assets.Descriptions);
                    groups[binaryGroup] = new ConfigGroup(group.Name, group.Loader, deserializer, group.Tables.ToArray());
                }
                var database = new MobaConfigDatabase(textAssetLoader: assets);
                database.LoadFromGroups(groups);
                timer.Stop();
                return (database, timer.Elapsed.TotalMilliseconds, deserializer?.Hits ?? 0);
            }
        }

        [Test]
        public void LocalCandidateConfigReuse_AllTablesMatchOriginalDecoder()
        {
            var assets = new ResourcesTextAssetLoader();
            var original = MobaLubanConfigGroups.Create(assets,
                MobaRuntimeConfigTableRegistry.Tables.Select(table => table.FilePath).ToArray());
            var expected = new Dictionary<Type, string>();
            foreach (var group in original)
                foreach (var table in group.Tables)
                {
                    Assert.That(group.Loader.TryLoad(table.FilePath, out var bytes, out var text), Is.True);
                    expected.Add(table.DtoType, JsonConvert.SerializeObject(bytes != null
                        ? group.Deserializer.DeserializeFromBytes(bytes, table.DtoType)
                        : group.Deserializer.DeserializeFromText(text, table.DtoType)));
                }
            using var trial = new LocalCandidateConfigDescriptionReuse();
            for (var attempt = 0; attempt < 2; attempt++)
                trial.Load(assets, groups =>
                {
                    foreach (var group in groups)
                        foreach (var table in group.Tables)
                        {
                            Assert.That(group.Loader.TryLoad(table.FilePath, out var bytes, out var text), Is.True);
                            var rows = bytes != null ? group.Deserializer.DeserializeFromBytes(bytes, table.DtoType)
                                : group.Deserializer.DeserializeFromText(text, table.DtoType);
                            Assert.That(JsonConvert.SerializeObject(rows), Is.EqualTo(expected[table.DtoType]),
                                table.FilePath + " attempt=" + attempt);
                        }
                });
            Assert.That(trial.Hits, Is.GreaterThan(0));
        }

        [Test]
        public void LocalCandidateConfigReuse_RecipeOverlayDoesNotContaminateNextWorld()
        {
            var assets = new ResourcesTextAssetLoader();
            using var trial = new LocalCandidateConfigDescriptionReuse();
            var baseline = new MobaConfigDatabase(textAssetLoader: assets);
            new LubanGroupsMobaConfigLoadProfile(assets).Load(baseline);
            var expected = baseline.GetCharacter(1001).SkillIds.ToArray();
            Assert.That(expected, Is.Not.Empty);
            var overlaid = new MobaConfigDatabase(textAssetLoader: assets);
            trial.Load(assets, groups => overlaid.LoadFromGroups(groups.Select(group =>
                (IConfigGroup)new ConfigGroup(group.Name, group.Loader,
                    new ConfigOverlayDeserializer(group.Deserializer), group.Tables.ToArray())).ToArray()));
            Assert.That(overlaid.GetCharacter(1001).SkillIds, Is.Empty);

            var fresh = new MobaConfigDatabase(textAssetLoader: assets);
            trial.CreateProfile(assets).Load(fresh);
            Assert.That(trial.Hits, Is.GreaterThan(0));
            Assert.That(fresh.GetCharacter(1001).SkillIds, Is.EqualTo(expected));
            Assert.That(overlaid.GetCharacter(1001).SkillIds, Is.Empty);
            Assert.That(fresh.Version, Is.EqualTo(overlaid.Version));
        }

        [Test]
        public void LocalCandidateConfigReuse_ParsedValuesComparisonAndIsolation()
        {
            var assets = new ResourcesTextAssetLoader();
            using var descriptions = new LocalCandidateConfigDescriptionReuse(
                LocalCandidateConfigDescriptionReuse.MaxEntries, LocalCandidateConfigDescriptionReuse.MaxPayloadBytes, false);
            using var values = new LocalCandidateConfigDescriptionReuse();
            var allocationMethod = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
            var allocated = allocationMethod == null ? null : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), allocationMethod);
            var previousValues = default(MobaConfigDatabase);
            for (var pair = -2; pair < 6; pair++)
                foreach (var parsed in pair % 2 == 0 ? new[] { false, true } : new[] { true, false })
                {
                    var holder = parsed ? values : descriptions;
                    var bytesBefore = allocated?.Invoke();
                    var gc0 = GC.CollectionCount(0);
                    var gc1 = GC.CollectionCount(1);
                    var gc2 = GC.CollectionCount(2);
                    var watch = Stopwatch.StartNew();
                    var database = new MobaConfigDatabase(textAssetLoader: assets);
                    holder.CreateProfile(assets).Load(database);
                    watch.Stop();
                    var allocation = allocated?.Invoke() - bytesBefore;
                    if (parsed)
                    {
                        Assert.That(holder.HasRetainedVersion, Is.True);
                        foreach (var pin in LocalCandidateConfigValueSchema.Pins)
                            if (pin.Value != LocalCandidateConfigValueCodec.ShapeIdentity(pin.Key))
                                TestContext.WriteLine("config-shape-mismatch " + pin.Key.FullName + " " + LocalCandidateConfigValueCodec.ShapeIdentity(pin.Key));
                        Assert.That(holder.UnsupportedTables, Is.Zero, holder.LastUnsupportedType);
                        if (previousValues != null)
                        {
                            Assert.That(holder.ValueHits, Is.EqualTo(31));
                            Assert.That(holder.LastDecodeTicks, Is.Zero);
                            Assert.That(database.GetCharacter(1001).SkillIds, Is.Not.SameAs(previousValues.GetCharacter(1001).SkillIds));
                            Assert.That(database.GetCharacter(1001).SkillIds, Is.EqualTo(previousValues.GetCharacter(1001).SkillIds));
                        }
                        previousValues = database;
                    }
                    if (pair >= 0) TestContext.WriteLine(JsonConvert.SerializeObject(new
                    {
                        kind = "config-value-comparison", pair, parsed, totalMs = watch.Elapsed.TotalMilliseconds,
                        allocatedBytes = allocation, allocationCounterValid = allocation > 0,
                        gc0 = GC.CollectionCount(0) - gc0, gc1 = GC.CollectionCount(1) - gc1, gc2 = GC.CollectionCount(2) - gc2,
                        holder.ValueHits, holder.UnsupportedTables, holder.RetainedPayloadBytes,
                        decodeMs = holder.LastDecodeTicks * 1000d / Stopwatch.Frequency,
                        freezeMs = holder.LastFreezeTicks * 1000d / Stopwatch.Frequency,
                        materializeMs = holder.LastMaterializeTicks * 1000d / Stopwatch.Frequency,
                        verifyMs = holder.LastVerificationTicks * 1000d / Stopwatch.Frequency
                    }));
                }
        }

        /// <summary>
        /// 模拟配方在解码之后覆盖独立 DTO，验证复用描述不会保存世界私有内容。
        /// </summary>
        private sealed class ConfigOverlayDeserializer : ConfigGroupDeserializerBase
        {
            private readonly IConfigGroupDeserializer _source;
            internal ConfigOverlayDeserializer(IConfigGroupDeserializer source) => _source = source;
            public override bool CanHandle(Type type) => _source.CanHandle(type);
            public override Array DeserializeFromBytes(byte[] bytes, Type type) => Overlay(_source.DeserializeFromBytes(bytes, type));
            public override Array DeserializeFromText(string text, Type type) => Overlay(_source.DeserializeFromText(text, type));
            private static Array Overlay(Array rows)
            {
                if (rows is CharacterDTO[] characters)
                    foreach (var row in characters) if (row.Id == 1001) row.SkillIds = Array.Empty<int>();
                return rows;
            }
        }

        [TestCase(typeof(CharacterDTO))]
        [TestCase(typeof(BuffDTO))]
        public void LocalCandidateConfigReuse_ResourceChangeInvalidatesReuseAndBadDescriptionFallsBack(Type damagedType)
        {
            var assets = new SkillFlowTextOverlay(new ResourcesTextAssetLoader());
            using var trial = new LocalCandidateConfigDescriptionReuse(
                LocalCandidateConfigDescriptionReuse.MaxEntries, LocalCandidateConfigDescriptionReuse.MaxPayloadBytes, false);
            var first = Load();
            Assert.That(trial.Hits, Is.Zero);
            Load();
            var expectedHits = trial.Hits;
            Assert.That(expectedHits, Is.GreaterThan(0));

            Assert.That(assets.TryLoadText(SkillFlowTextOverlay.Path, out var original), Is.True);
            var flows = JArray.Parse(original);
            var row = (JObject)flows[0];
            var flowId = row.Value<int>("Id");
            var originalName = first.GetSkillFlow(flowId).Name;
            var revisedName = originalName + " (局部测试资源换版)";
            row["Name"] = revisedName;
            assets.Replacement = flows.ToString(Formatting.None);

            var revised = Load();
            Assert.That(trial.Hits, Is.Zero, "相同加载器上的内容变化也必须使上一版全部失效。");
            Assert.That(revised.GetSkillFlow(flowId).Name, Is.EqualTo(revisedName));
            Assert.That(first.GetSkillFlow(flowId).Name, Is.EqualTo(originalName));

            var version = typeof(LocalCandidateConfigDescriptionReuse).GetField("_version", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(trial);
            var descriptions = (Dictionary<Type, string>)version.GetType().GetProperty("Descriptions",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(version);
            descriptions[damagedType] = "{";
            var fallback = Load();
            Assert.That(trial.Fallbacks, Is.EqualTo(1));
            Assert.That(trial.Hits, Is.EqualTo(expectedHits - 1));
            Assert.That(fallback.Version, Is.EqualTo(revised.Version), "坏描述不应造成额外提交。");
            Assert.That(fallback.GetCharacter(1001).SkillIds, Is.EqualTo(revised.GetCharacter(1001).SkillIds));
            Assert.That(fallback.GetCharacter(1001).SkillIds, Is.Not.SameAs(revised.GetCharacter(1001).SkillIds));
            Assert.That(fallback.GetSkillFlow(flowId).Name, Is.EqualTo(revisedName));

            var retried = Load();
            Assert.That(trial.Fallbacks, Is.Zero);
            Assert.That(trial.Hits, Is.EqualTo(expectedHits - 1), "坏描述已逐出，下次按源重建。");
            Assert.That(retried.GetCharacter(1001).SkillIds, Is.EqualTo(revised.GetCharacter(1001).SkillIds));
            Load();
            Assert.That(trial.Hits, Is.EqualTo(expectedHits));

            MobaConfigDatabase Load()
            {
                var database = new MobaConfigDatabase(textAssetLoader: assets);
                trial.CreateProfile(assets).Load(database);
                return database;
            }
        }

        [TestCase(1, LocalCandidateConfigDescriptionReuse.MaxPayloadBytes)]
        [TestCase(LocalCandidateConfigDescriptionReuse.MaxEntries, 1)]
        public void LocalCandidateConfigReuse_CapacityBypassesWithoutDroppingConfiguration(int entries, int payload)
        {
            var assets = new ResourcesTextAssetLoader();
            using var trial = new LocalCandidateConfigDescriptionReuse(entries, payload);
            var original = new MobaConfigDatabase(textAssetLoader: assets);
            new LubanGroupsMobaConfigLoadProfile(assets).Load(original);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var candidate = new MobaConfigDatabase(textAssetLoader: assets);
                trial.CreateProfile(assets).Load(candidate);
                Assert.That(trial.HasRetainedVersion, Is.False);
                Assert.That(trial.Hits, Is.Zero);
                Assert.That(candidate.Version, Is.EqualTo(original.Version));
                Assert.That(candidate.GetCharacter(1001).SkillIds, Is.EqualTo(original.GetCharacter(1001).SkillIds));
            }
        }

        [Test]
        public void LocalCandidateConfigReuse_DisposeReleasesVersionAndKeepsOriginalLoading()
        {
            var assets = new ResourcesTextAssetLoader();
            using var trial = new LocalCandidateConfigDescriptionReuse();
            var profile = trial.CreateProfile(assets);
            profile.Load(new MobaConfigDatabase(textAssetLoader: assets));
            Assert.That(trial.HasRetainedVersion, Is.True);
            trial.Dispose();

            var candidate = new MobaConfigDatabase(textAssetLoader: assets);
            profile.Load(candidate);
            Assert.That(trial.HasRetainedVersion, Is.False);
            Assert.That(trial.Hits, Is.Zero);
            Assert.That(candidate.GetCharacter(1001), Is.Not.Null);
        }

        [Test]
        public void LocalCandidateConfigReuse_VerificationFaultFallsBackAndOriginalFailureStillSurfaces()
        {
            var assets = new SkillFlowTextOverlay(new ResourcesTextAssetLoader());
            using var trial = new LocalCandidateConfigDescriptionReuse();
            var profile = trial.CreateProfile(assets);
            profile.Load(new MobaConfigDatabase(textAssetLoader: assets));
            Assert.That(trial.HasRetainedVersion, Is.True);

            assets.RemainingReadFailures = 1;
            var fallback = new MobaConfigDatabase(textAssetLoader: assets);
            profile.Load(fallback);
            Assert.That(trial.HasRetainedVersion, Is.False);
            Assert.That(trial.Hits, Is.Zero);
            Assert.That(fallback.GetCharacter(1001), Is.Not.Null);

            profile.Load(new MobaConfigDatabase(textAssetLoader: assets));
            assets.RemainingReadFailures = 2;
            var actual = Assert.Catch(() => profile.Load(new MobaConfigDatabase(textAssetLoader: assets)));
            Assert.That(trial.HasRetainedVersion, Is.False);
            Assert.That(assets.RemainingReadFailures, Is.Zero);
            assets.RemainingReadFailures = 1;
            var expected = Assert.Catch(() => new LubanGroupsMobaConfigLoadProfile(assets)
                .Load(new MobaConfigDatabase(textAssetLoader: assets)));
            Assert.That(actual.GetType(), Is.EqualTo(expected.GetType()));
            Assert.That(actual.Message, Is.EqualTo(expected.Message));
        }

        /// <summary>
        /// 测试用资源覆盖，只改变正式加载器读取的本地技能流文本，不写发布资源。
        /// </summary>
        private sealed class SkillFlowTextOverlay : ITextAssetLoader
        {
            internal const string Path = MobaConfigPaths.DefaultResourcesDir + "/" + MobaConfigPaths.SkillFlowsFile + ".json";
            private readonly ITextAssetLoader _inner;
            internal SkillFlowTextOverlay(ITextAssetLoader inner) => _inner = inner;
            internal string Replacement { get; set; }
            internal int RemainingReadFailures { get; set; }

            public bool TryLoadText(string path, out string text)
            {
                if (path == Path && RemainingReadFailures > 0)
                {
                    RemainingReadFailures--;
                    throw new IOException("定向配置资源读取失败。");
                }
                if (path != Path || Replacement == null) return _inner.TryLoadText(path, out text);
                text = Replacement;
                return true;
            }

            public bool TryLoadBytes(string path, out byte[] bytes) => _inner.TryLoadBytes(path, out bytes);
        }

        /// <summary>
        /// 仅用于对照试验：两组共享同一封存资源版本，未采集的依赖拒绝读取。
        /// </summary>
        private sealed class FrozenConfigSources : ITextAssetLoader
        {
            private readonly Dictionary<string, string> _text = new(StringComparer.Ordinal);
            private readonly Dictionary<string, byte[]> _binary = new(StringComparer.Ordinal);
            private ITextAssetLoader _source;

            internal FrozenConfigSources(ITextAssetLoader source) => _source = source;
            internal Dictionary<Type, string> Descriptions { get; } = new();
            internal void Seal() => _source = null;

            internal bool Matches(ITextAssetLoader source)
            {
                foreach (var entry in _text)
                    if (!string.Equals(entry.Value, source.TryLoadText(entry.Key, out var text) ? text : null, StringComparison.Ordinal))
                        return false;
                foreach (var entry in _binary)
                {
                    var current = source.TryLoadBytes(entry.Key, out var data) ? data : null;
                    if (entry.Value == null ? current != null : current == null || !entry.Value.AsSpan().SequenceEqual(current))
                        return false;
                }
                return true;
            }

            public bool TryLoadText(string path, out string text)
            {
                if (!_text.TryGetValue(path, out text))
                {
                    if (_source == null) throw new InvalidOperationException($"未封存的配置文本：{path}");
                    _text[path] = text = _source.TryLoadText(path, out var value) ? value : null;
                }
                return text != null;
            }

            public bool TryLoadBytes(string path, out byte[] bytes)
            {
                if (!_binary.TryGetValue(path, out var data))
                {
                    if (_source == null) throw new InvalidOperationException($"未封存的配置资源：{path}");
                    _binary[path] = data = _source.TryLoadBytes(path, out var value) ? (byte[])value.Clone() : null;
                }
                bytes = data == null ? null : (byte[])data.Clone();
                return bytes != null;
            }
        }

        /// <summary>
        /// 按类型复用当前资源版本的表描述，仍为每次配置提交重新生成 DTO。
        /// </summary>
        private sealed class DescriptionTrial : ConfigGroupDeserializerBase
        {
            private readonly MobaLubanBinaryGroupDeserializer _inner;
            private readonly Dictionary<Type, string> _descriptions;

            internal DescriptionTrial(MobaLubanBinaryGroupDeserializer inner, Dictionary<Type, string> descriptions)
            {
                _inner = inner;
                _descriptions = descriptions;
            }

            internal int Hits { get; private set; }
            internal int Fallbacks { get; private set; }

            public override Array DeserializeFromBytes(byte[] bytes, Type dtoType)
            {
                if (_descriptions.TryGetValue(dtoType, out var description))
                {
                    try
                    {
                        var reused = _inner.CreateRows(description, dtoType);
                        Hits++;
                        return reused;
                    }
                    catch (JsonException)
                    {
                        _descriptions.Remove(dtoType);
                        Fallbacks++;
                        return _inner.DeserializeFromBytes(bytes, dtoType);
                    }
                }
                description = _inner.DescribeTable(bytes, dtoType);
                var rows = _inner.CreateRows(description, dtoType);
                _descriptions.Add(dtoType, description);
                return rows;
            }

            public override Array DeserializeFromText(string text, Type dtoType) => _inner.DeserializeFromText(text, dtoType);

            public override bool CanHandle(Type dtoType) => _inner.CanHandle(dtoType);
        }

        private const string GatewayConfigPath =
            "Packages/com.abilitykit.demo.moba.view.runtime/Configs/BattleStart/BattleGatewayConfig.asset";
        private const string RemotePresetPath =
            "Packages/com.abilitykit.demo.moba.view.runtime/Configs/BattleStart/BattleStartPreset_远程.asset";

        [Test]
        public void PackageResources_DirectTextLoad_ShouldResolveActorStateMachineProfiles()
        {
            var loader = new ResourcesTextAssetLoader();

            Assert.That(loader.TryLoadText("moba/actor_state_machines", out var json), Is.True);
            StringAssert.Contains("ying_zheng_ultimate_projectile", json);
            var catalog = new MobaActorStateMachineProfileCatalog();
            try
            {
                Assert.That(MobaActorStateMachineProfileJsonLoader.LoadJson(json, catalog), Is.GreaterThanOrEqualTo(1));
                Assert.That(catalog.TryGet("ying_zheng_ultimate_projectile", out _), Is.True);
            }
            finally { catalog.Dispose(); }
        }

        [Test]
        public void ProductionGraphsAndTriggers_ShouldUseEditorPublishedResources()
        {
            var loader = new ResourcesTextAssetLoader();
            Assert.That(MobaCharacterHfsmProfile.LoadDefinition(loader).DefinitionId,
                Is.EqualTo(MobaCharacterHfsmProfile.Id));
            Assert.That(System.Array.Exists(MobaTriggerPlanLoadProfile.Default.Entries,
                entry => entry.Path == "moba/effect_plans.json"), Is.False);
        }

        [Test]
        public void DefaultProductionResources_ShouldPassCompleteRuntimeValidationContract()
        {
            using (var harness = MobaSkillConfigTestHarness.CreateForSinglePlayer(
                       new[] { 10010101 },
                       worldId: "production_runtime_validation",
                       heroId: 1001,
                       attributeTemplateId: 1001,
                       validationMode: MobaRuntimeValidationMode.BootstrapStrict))
            {
                Assert.That(
                    harness.World.Services.TryResolve<IMobaRuntimeValidationHistory>(out var history),
                    Is.True,
                    "Strict bootstrap must register runtime validation history.");
                Assert.That(
                    history.TryGetLastReport(out var report),
                    Is.True,
                    "Strict bootstrap must execute the production validation contract.");
                Assert.That(report.ShouldBlockStartup, Is.False, report.FormatAllEntries());
            }
        }

        [Test]
        public void MultiplayerProductionAssets_ShouldUseCanonicalGatewayProtocol()
        {
            var gateway = AssetDatabase.LoadAssetAtPath<BattleGatewayConfigSO>(GatewayConfigPath);
            var preset = AssetDatabase.LoadAssetAtPath<BattleStartPresetSO>(RemotePresetPath);

            Assert.That(gateway, Is.Not.Null, GatewayConfigPath);
            Assert.That(preset, Is.Not.Null, RemotePresetPath);
            Assert.That(gateway.UseGatewayTransport, Is.True);
            Assert.That(gateway.Host, Is.EqualTo("127.0.0.1"));
            Assert.That(gateway.Port, Is.EqualTo(4000));
            Assert.That(gateway.RoomType, Is.EqualTo("moba"));
            Assert.That(gateway.RoomTitle, Is.EqualTo("MOBA Room"));
            Assert.That(gateway.MaxPlayers, Is.EqualTo(2));
            Assert.That(gateway.MinPlayers, Is.EqualTo(2));
            Assert.That(gateway.RoomListLimit, Is.EqualTo(10));
            Assert.That(gateway.RestoreRoomOnEntry, Is.True);
            Assert.That(gateway.AutoReadyDefaultLoadout, Is.True);
            Assert.That(gateway.DefaultHeroId, Is.EqualTo(3001));
            Assert.That(gateway.DefaultAttributeTemplateId, Is.EqualTo(3001));
            Assert.That(gateway.DefaultBasicAttackSkillId, Is.EqualTo(30010601));
            Assert.That(gateway.DefaultSkillIds, Is.EqualTo(new[] { 30010101, 30010201, 30010301, 30010401 }));
            Assert.That(gateway.SecondPlayerHeroId, Is.EqualTo(3005));
            Assert.That(gateway.SecondPlayerTeamId, Is.EqualTo(2));
            Assert.That(gateway.SecondPlayerAttributeTemplateId, Is.EqualTo(3005));
            Assert.That(gateway.SecondPlayerBasicAttackSkillId, Is.EqualTo(30050101));
            Assert.That(gateway.SecondPlayerSkillIds, Is.EqualTo(new[] { 30050201, 30050301, 30050401, 30050501 }));
            Assert.That(gateway.StarterSceneName, Is.EqualTo("StarterScene"));
            Assert.That(preset.HostMode, Is.EqualTo(BattleHostMode.GatewayRemote));
            Assert.That(preset.GatewaySO, Is.SameAs(gateway));
            Assert.That(gateway.TryValidateFormalLobby(out var validationError), Is.True, validationError);

            var launchSpec = gateway.BuildRoomLaunchSpec("session", "release", "server-a");
            Assert.That(launchSpec.SessionToken, Is.EqualTo("session"));
            Assert.That(launchSpec.Region, Is.EqualTo("release"));
            Assert.That(launchSpec.ServerId, Is.EqualTo("server-a"));
            Assert.That(launchSpec.RoomType, Is.EqualTo("moba"));
            Assert.That(launchSpec.RoomTitle, Is.EqualTo("MOBA Room"));
            Assert.That(launchSpec.MaxPlayers, Is.EqualTo(2));
            Assert.That(launchSpec.MinPlayers, Is.EqualTo(2));

            var loadout = gateway.BuildDefaultLoadout();
            Assert.That(loadout.HeroId, Is.EqualTo(3001));
            Assert.That(loadout.TeamId, Is.EqualTo(1));
            Assert.That(loadout.SpawnPointId, Is.EqualTo(0));
            Assert.That(loadout.Level, Is.EqualTo(1));
            Assert.That(loadout.AttributeTemplateId, Is.EqualTo(3001));
            Assert.That(loadout.BasicAttackSkillId, Is.EqualTo(30010601));
            Assert.That(loadout.SkillIds, Is.EqualTo(new[] { 30010101, 30010201, 30010301, 30010401 }));

            var secondPlayerLoadout = gateway.BuildSecondPlayerLoadout();
            Assert.That(secondPlayerLoadout.HeroId, Is.EqualTo(3005));
            Assert.That(secondPlayerLoadout.TeamId, Is.EqualTo(2));
            Assert.That(secondPlayerLoadout.SpawnPointId, Is.EqualTo(0));
            Assert.That(secondPlayerLoadout.Level, Is.EqualTo(1));
            Assert.That(secondPlayerLoadout.AttributeTemplateId, Is.EqualTo(3005));
            Assert.That(secondPlayerLoadout.BasicAttackSkillId, Is.EqualTo(30050101));
            Assert.That(secondPlayerLoadout.SkillIds, Is.EqualTo(new[] { 30050201, 30050301, 30050401, 30050501 }));
        }

        [Test]
        public void LocalBattlePreset_ShouldLoadJhinWithQwerAndFourShotBasicAttack()
        {
            const string localPresetPath =
                "Packages/com.abilitykit.demo.moba.view.runtime/Configs/BattleStart/BattleStartPreset_本地.asset";
            var preset = AssetDatabase.LoadAssetAtPath<BattleStartPresetSO>(localPresetPath);

            Assert.That(preset, Is.Not.Null, localPresetPath);
            Assert.That(preset.HostMode, Is.EqualTo(BattleHostMode.Local));
            Assert.That(preset.PlayersSO, Is.Not.Null);
            Assert.That(preset.PlayersSO.Team1Players, Is.Not.Empty);

            var jhin = preset.PlayersSO.Team1Players[0];
            Assert.That(jhin.HeroId, Is.EqualTo(3001));
            Assert.That(jhin.AttributeTemplateId, Is.EqualTo(3001));
            Assert.That(jhin.BasicAttackSkillId, Is.EqualTo(30010601));
            Assert.That(jhin.SkillIds, Is.EqualTo(new[] { 30010101, 30010201, 30010301, 30010401 }));

            Assert.That(preset.PlayersSO.Team2Players, Is.Not.Empty);
            var gragas = preset.PlayersSO.Team2Players[0];
            Assert.That(gragas.HeroId, Is.EqualTo(3005));
            Assert.That(gragas.AttributeTemplateId, Is.EqualTo(3005));
            Assert.That(gragas.BasicAttackSkillId, Is.EqualTo(30050101));
            Assert.That(gragas.SkillIds, Is.EqualTo(new[] { 30050201, 30050301, 30050401, 30050501 }));
        }

        [Test]
        public void SkillButtonTemplate_InvalidRawValues_AreReportedAsNonBlockingWarnings()
        {
            var config = new MobaTestConfigBuilder()
                .AddDtos(new SkillButtonTemplateDTO
                {
                    Id = 7101,
                    Name = "InvalidButtonTemplate",
                    AimMode = 2,
                    IndicatorShape = 9,
                    UsePointMode = -1,
                    DashDistance = -1f,
                    LongPressSeconds = 0f,
                    AimMaxRadius = 0f,
                })
                .BuildDatabase();
            var report = new MobaRuntimeValidationReport();
            var validator = new MobaBattleConfigReferenceValidator();

            validator.Validate(
                new MobaRuntimeValidationContext(new ConfigOnlyWorldResolver(config), "test"),
                report);

            Assert.That(report.ShouldBlockStartup, Is.False, report.FormatAllEntries());
            Assert.That(report.WarningCount, Is.GreaterThanOrEqualTo(4), report.FormatAllEntries());
            AssertWarning(report, "skillButtonTemplate.7101.aimMode");
            AssertWarning(report, "skillButtonTemplate.7101.indicatorShape");
            AssertWarning(report, "skillButtonTemplate.7101.usePointMode");
            AssertWarning(report, "skillButtonTemplate.7101.dashDistance");
            AssertNoWarning(report, "skillButtonTemplate.7101.longPressSeconds");
            AssertNoWarning(report, "skillButtonTemplate.7101.aimMaxRadius");
        }

        [Test]
        public void BuffDispelPolicy_InvalidAndRedundantValues_AreReportedWithStableCodes()
        {
            AbilityKit.GameplayTags.GameplayTagManager.Instance.RegisterTags(new[] { "State.ControlImmune" });
            var config = new MobaTestConfigBuilder()
                .AddDtos(
                    CreateBuffDto(7201, dispelPolicy: 99, dispelCategory: 0),
                    CreateBuffDto(7202, dispelPolicy: 1, dispelCategory: -1),
                    CreateBuffDto(
                        7203,
                        dispelPolicy: 2,
                        dispelCategory: 7,
                        dispelBlockedByTagNames: new[] { "State.ControlImmune" }))
                .BuildDatabase();
            var report = new MobaRuntimeValidationReport();
            var validator = new MobaBattleConfigReferenceValidator();

            validator.Validate(
                new MobaRuntimeValidationContext(new ConfigOnlyWorldResolver(config), "test"),
                report);

            Assert.That(report.ShouldBlockStartup, Is.True, report.FormatAllEntries());
            AssertEntry(
                report,
                MobaRuntimeValidationSeverity.Error,
                "buff.7201.dispelPolicy",
                "moba.buff.dispel.invalid_policy");
            AssertEntry(
                report,
                MobaRuntimeValidationSeverity.Error,
                "buff.7202.dispelCategory",
                "moba.buff.dispel.negative_category");
            AssertEntry(
                report,
                MobaRuntimeValidationSeverity.Warning,
                "buff.7203.dispelCategory",
                "moba.buff.dispel.redundant_category");
            AssertEntry(
                report,
                MobaRuntimeValidationSeverity.Warning,
                "buff.7203.dispelBlockedByTags",
                "moba.buff.dispel.redundant_blocked_tags");
        }

        private static BuffDTO CreateBuffDto(
            int id,
            int dispelPolicy,
            int dispelCategory,
            string[] dispelBlockedByTagNames = null)
        {
            return new BuffDTO
            {
                Id = id,
                Name = "dispel-validation-" + id,
                DurationMs = 1000,
                MaxStacks = 1,
                OnAddEffects = Array.Empty<int>(),
                OnRemoveEffects = Array.Empty<int>(),
                OnIntervalEffects = Array.Empty<int>(),
                TriggerIds = Array.Empty<int>(),
                TagNames = Array.Empty<string>(),
                Modifiers = Array.Empty<ContinuousModifierDTO>(),
                DispelPolicy = dispelPolicy,
                DispelCategory = dispelCategory,
                DispelBlockedByTagNames = dispelBlockedByTagNames ?? Array.Empty<string>(),
            };
        }

        private static void AssertEntry(
            MobaRuntimeValidationReport report,
            MobaRuntimeValidationSeverity severity,
            string path,
            string code)
        {
            foreach (var entry in report.Entries)
            {
                if (entry.Severity == severity && entry.Path == path && entry.Code == code)
                {
                    return;
                }
            }

            Assert.Fail($"Expected {severity} at {path} with code {code}. {report.FormatAllEntries()}");
        }

        private static void AssertWarning(MobaRuntimeValidationReport report, string path)
        {
            foreach (var entry in report.Entries)
            {
                if (entry.Severity == MobaRuntimeValidationSeverity.Warning && entry.Path == path)
                {
                    return;
                }
            }

            Assert.Fail("Expected warning at " + path + ". " + report.FormatAllEntries());
        }

        private static void AssertNoWarning(MobaRuntimeValidationReport report, string path)
        {
            foreach (var entry in report.Entries)
            {
                Assert.That(
                    entry.Severity == MobaRuntimeValidationSeverity.Warning && entry.Path == path,
                    Is.False,
                    report.FormatAllEntries());
            }
        }

        private sealed class ConfigOnlyWorldResolver : IWorldResolver
        {
            private readonly MobaConfigDatabase _config;

            public ConfigOnlyWorldResolver(MobaConfigDatabase config)
            {
                _config = config;
            }

            public object Resolve(Type serviceType)
            {
                if (TryResolve(serviceType, out var service)) return service;
                throw new InvalidOperationException("Service not registered: " + serviceType);
            }

            public T Resolve<T>()
            {
                return (T)Resolve(typeof(T));
            }

            public bool TryResolve(Type serviceType, out object service)
            {
                if (serviceType == typeof(MobaConfigDatabase))
                {
                    service = _config;
                    return true;
                }

                service = null;
                return false;
            }

            public bool TryResolve<T>(out T service)
            {
                if (TryResolve(typeof(T), out var value) && value is T typed)
                {
                    service = typed;
                    return true;
                }

                service = default;
                return false;
            }
        }
    }
}
