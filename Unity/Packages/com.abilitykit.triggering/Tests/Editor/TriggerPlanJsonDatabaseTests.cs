using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.Core.Eventing;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using AbilityKit.Triggering.Validation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace AbilityKit.Triggering.Tests
{
    public sealed class TriggerPlanJsonDatabaseTests
    {
        private const string RuntimeRevisionSource = "{\"FormatVersion\":1,\"Triggers\":[{\"TriggerId\":4100,\"EventName\":\"test:revision\"}]}";

        [Test]
        public void RuntimeParsedTemplate_CopiesAllValueFieldsAndOwnsEveryMutableReference()
        {
            var source = (TriggerPlanJsonDatabase.TriggerPlanDatabaseDto)CreateSample(
                typeof(TriggerPlanJsonDatabase.TriggerPlanDatabaseDto), 0);
            var before = JToken.FromObject(source);
            var template = TriggerPlanJsonDatabase.RuntimeParsedTemplate.Capture(source, 8 * 1024 * 1024);
            Assert.That(template, Is.Not.Null);
            var first = template.CreateValue();
            var second = template.CreateValue();
            Assert.That(JToken.DeepEquals(before, JToken.FromObject(first)), Is.True);
            Assert.That(JToken.DeepEquals(before, JToken.FromObject(second)), Is.True);
            AssertIndependent(source, first);
            AssertIndependent(first, second);
            source.Strings.Clear();
            first.Triggers.Clear();
            second.Blackboards.Clear();
            Assert.That(JToken.DeepEquals(before, JToken.FromObject(template.CreateValue())), Is.True,
                "任何交付对象均不能污染私有模板，包括首次源 DTO");
        }

        [Test]
        public void RuntimeParsedTemplate_DeclinesByteNodeDepthAndCyclicGraphs()
        {
            var value = new TriggerPlanJsonDatabase.TriggerPlanDatabaseDto();
            Assert.That(TriggerPlanJsonDatabase.RuntimeParsedTemplate.Capture(value, 1), Is.Null);
            value.Triggers = new List<TriggerPlanJsonDatabase.TriggerPlanDto>(
                new TriggerPlanJsonDatabase.TriggerPlanDto[32768]);
            Assert.That(TriggerPlanJsonDatabase.RuntimeParsedTemplate.Capture(value, 8 * 1024 * 1024), Is.Null);
            var node = new TriggerPlanJsonDatabase.ExecutionNodeDto();
            node.Children = new List<TriggerPlanJsonDatabase.ExecutionNodeDto> { node };
            value.Triggers = new List<TriggerPlanJsonDatabase.TriggerPlanDto> {
                new TriggerPlanJsonDatabase.TriggerPlanDto { ExecutionRoot = node } };
            Assert.That(TriggerPlanJsonDatabase.RuntimeParsedTemplate.Capture(value, 8 * 1024 * 1024), Is.Null);
            node.Children.Clear();
            for (var i = 0; i < 128; i++)
            {
                var child = new TriggerPlanJsonDatabase.ExecutionNodeDto();
                node.Children = new List<TriggerPlanJsonDatabase.ExecutionNodeDto> { child };
                node = child;
            }
            Assert.That(TriggerPlanJsonDatabase.RuntimeParsedTemplate.Capture(value, 8 * 1024 * 1024), Is.Null);
        }

        [Test]
        public void RuntimeDocument_TemplateLimitFallsBackToTextAndKeepsPublishedMeaning()
        {
            var json = "{\"FormatVersion\":1,\"Triggers\":[],\"Strings\":{" +
                string.Join(",", Enumerable.Range(1, 17000).Select(i => "\"" + i + "\":\"value\"")) + "}}";
            var reference = new TriggerPlanJsonDatabase();
            reference.LoadFromJson(json);
            Assert.That(reference.LastDocumentLoadTiming.HasValue, Is.False);
            var database = new TriggerPlanJsonDatabase();
            database.LoadFromJson(json, "large", null, out var document);
            Assert.That(document, Is.Not.Null);
            Assert.That(document.ParsedValueBytes, Is.Zero);
            database.LoadFromJson(json, "large", document, out var reused);
            Assert.That(reused, Is.SameAs(document));
            Assert.That(database.LastDocumentLoadTiming.Value.TemplateHit, Is.False);
            Assert.That(database.ContentRevision, Is.EqualTo(reference.ContentRevision));
            Assert.That(database.TryGetString(17000, out var text), Is.True);
            Assert.That(text, Is.EqualTo("value"));
        }

        /* 仅测试使用反射生成各字段非默认值；生产模板复制按显式值族执行。 */
        private static object CreateSample(Type type, int depth)
        {
            if (type == typeof(string)) return "字段-" + depth;
            if (type == typeof(bool)) return depth % 2 == 0;
            if (type.IsEnum) return Enum.ToObject(type, 1);
            if (type.IsPrimitive) return System.Convert.ChangeType(17 + depth, type);
            if (depth > 7) return null;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                var list = (System.Collections.IList)Activator.CreateInstance(type);
                list.Add(CreateSample(type.GenericTypeArguments[0], depth + 1));
                list.Add(null);
                return list;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                var dictionary = (System.Collections.IDictionary)Activator.CreateInstance(type);
                dictionary.Add(CreateSample(type.GenericTypeArguments[0], depth + 1),
                    CreateSample(type.GenericTypeArguments[1], depth + 1));
                return dictionary;
            }
            Assert.That(type.IsSealed, Is.True, "新增值族必须先声明独立复制合同");
            var value = Activator.CreateInstance(type);
            foreach (var field in type.GetFields())
            {
                var sample = CreateSample(field.FieldType, depth + 1);
                if (field.FieldType == typeof(bool)) sample = !(bool)field.GetValue(value);
                field.SetValue(value, sample);
            }
            return value;
        }

        private static void AssertIndependent(object source, object copy)
        {
            if (source == null) { Assert.That(copy, Is.Null); return; }
            var type = source.GetType();
            if (type == typeof(string) || type.IsValueType) return;
            Assert.That(copy, Is.Not.SameAs(source), type.FullName);
            if (source is System.Collections.IDictionary map)
            {
                var other = (System.Collections.IDictionary)copy;
                foreach (var key in map.Keys) AssertIndependent(map[key], other[key]);
            }
            else if (source is System.Collections.IList list)
            {
                var other = (System.Collections.IList)copy;
                for (var i = 0; i < list.Count; i++) AssertIndependent(list[i], other[i]);
            }
            else foreach (var field in type.GetFields())
                AssertIndependent(field.GetValue(source), field.GetValue(copy));
        }

        [Test]
        public void RuntimeDocument_DoesNotShareMutableArgumentsOrMaterializedBlackboards()
        {
            var json = "{\"FormatVersion\":1,\"Triggers\":[{\"TriggerId\":1,\"Actions\":[{\"ActionId\":2," +
                "\"Args\":{\"amount\":{\"Kind\":\"Const\",\"ConstValue\":4}}}]}],\"Blackboards\":[" +
                "{\"BoardId\":1,\"Scope\":\"global\",\"Keys\":[{\"KeyId\":2,\"Type\":\"Int\",\"IntValue\":4}]}," +
                "{\"BoardId\":3,\"Scope\":\"owner\",\"Keys\":[{\"KeyId\":2,\"Type\":\"Int\",\"IntValue\":5}]}]}";
            var first = new TriggerPlanJsonDatabase();
            var second = new TriggerPlanJsonDatabase();
            first.LoadFromJson(json, "first", null, out var document);
            second.LoadFromJson(json, "second", document, out var reused);
            Assert.That(reused, Is.SameAs(document));
            Assert.That(document.ParsedValueBytes, Is.GreaterThan(0));
            Assert.That(second.LastDocumentLoadTiming.Value.TemplateHit, Is.True);
            first.Records[0].Plan.Actions[0].Args.Clear();
            Assert.That(second.Records[0].Plan.Actions[0].Args.ContainsKey("amount"), Is.True);

            var globalFirst = new DictionaryBlackboardResolver();
            var globalSecond = new DictionaryBlackboardResolver();
            var ownerFirst = new OwnerBlackboardStore(globalFirst);
            var ownerSecond = new OwnerBlackboardStore(globalSecond);
            first.InitializeBlackboards(globalFirst);
            second.InitializeBlackboards(globalSecond);
            first.ConfigureOwnerBlackboards(ownerFirst);
            second.ConfigureOwnerBlackboards(ownerSecond);
            Assert.That(globalFirst.TryResolve(1, out var firstGlobal), Is.True);
            Assert.That(globalSecond.TryResolve(1, out var secondGlobal), Is.True);
            Assert.That(ownerFirst.GetOrCreate(7).TryResolve(3, out var firstOwner), Is.True);
            Assert.That(ownerSecond.GetOrCreate(7).TryResolve(3, out var secondOwner), Is.True);
            firstGlobal.SetInt(2, 99);
            firstOwner.SetInt(2, 99);
            Assert.That(secondGlobal.TryGetInt(2, out var globalValue), Is.True);
            Assert.That(secondOwner.TryGetInt(2, out var ownerValue), Is.True);
            Assert.That(globalValue, Is.EqualTo(4));
            Assert.That(ownerValue, Is.EqualTo(5));
            var third = new TriggerPlanJsonDatabase();
            third.LoadFromJson(json, "third", document, out _);
            Assert.That(third.Records[0].Plan.Actions[0].Args.ContainsKey("amount"), Is.True);
            Assert.That(third.Blackboards[0].Keys[0].IntValue, Is.EqualTo(4));
        }

        [Test]
        public void RuntimeDocument_ReusesParsedValuesAndPreservesRecordOrderAndIsolation()
        {
            var json = "{\"FormatVersion\":1,\"Triggers\":[{\"TriggerId\":1,\"Priority\":2,\"ExecutionRoot\":{\"Kind\":\"Sequence\",\"Children\":[]}}," +
                "{\"TriggerId\":1,\"Priority\":7}],\"Blackboards\":[{\"BoardId\":1,\"Scope\":\"global\",\"Keys\":[{\"KeyId\":2,\"Type\":\"Int\",\"IntValue\":4}]}]}";
            var first = new TriggerPlanJsonDatabase { CueFactory = new RevisionCueFactory() };
            var second = new TriggerPlanJsonDatabase { CueFactory = new RevisionCueFactory() };
            var reference = new TriggerPlanJsonDatabase();
            reference.LoadFromJson(json);
            first.LoadFromJson(json, "first", null, out var document);
            second.LoadFromJson(new string(json.ToCharArray()), "second", document, out var reused);
            Assert.That(reused, Is.SameAs(document));
            Assert.That(second.ContentRevision, Is.EqualTo(reference.ContentRevision));
            Assert.That(second.Records.Select(row => (row.TriggerId, row.Plan.Priority)),
                Is.EqualTo(reference.Records.Select(row => (row.TriggerId, row.Plan.Priority))));
            Assert.That(second.Records[0].ExecutionRoot, Is.Not.SameAs(first.Records[0].ExecutionRoot));
            Assert.That(second.Records[0].Plan.Cue, Is.Not.SameAs(first.Records[0].Plan.Cue));
            first.Blackboards[0].Keys[0].IntValue = 99;
            Assert.That(second.Blackboards[0].Keys[0].IntValue, Is.EqualTo(4));
            Assert.That(second.TryGetRecordByTriggerId(1, out var effective), Is.True);
            Assert.That(effective.Plan.Priority, Is.EqualTo(7));
        }

        [Test]
        public void RuntimeDocument_FailureDoesNotPublishAndSourceSettingsAndSizeBypass()
        {
            var factory = new RevisionCueFactory();
            var database = new TriggerPlanJsonDatabase { CueFactory = factory };
            database.LoadFromJson(RuntimeRevisionSource, "first", null, out var document);
            var version = database.MutationVersion;
            factory.Fail = true;
            Assert.Throws<InvalidOperationException>(() => database.LoadFromJson(RuntimeRevisionSource, "cue-failure", document, out _));
            Assert.Throws<InvalidOperationException>(() => database.LoadFromJson("{bad", "bad", document, out _));
            Assert.That(database.MutationVersion, Is.EqualTo(version));
            Assert.That(database.ContentRevision, Is.EqualTo(document.ContentRevision));
            factory.Fail = false;
            foreach (var json in new[] { "{\"format\":\"source\",\"triggers\":[]}",
                new string(' ', 2 * 1024 * 1024) + RuntimeRevisionSource })
            {
                database.LoadFromJson(json, "bypass", document, out var bypass);
                Assert.That(bypass, Is.Null);
                var original = new TriggerPlanJsonDatabase(); original.LoadFromJson(json);
                Assert.That(database.ContentRevision, Is.EqualTo(original.ContentRevision));
            }
            var settings = JsonConvert.DefaultSettings;
            try
            {
                JsonConvert.DefaultSettings = () => new JsonSerializerSettings();
                database.LoadFromJson(RuntimeRevisionSource, "settings", document, out var bypass);
                Assert.That(bypass, Is.Null);
            }
            finally { JsonConvert.DefaultSettings = settings; }
            var changed = RuntimeRevisionSource.Replace("4100", "4200");
            database.LoadFromJson(changed, "changed", document, out var next);
            Assert.That(next, Is.Not.SameAs(document));
            Assert.That(next.ContentRevision, Is.Not.EqualTo(document.ContentRevision));
        }

        [Test]
        public void RuntimeRevisionCache_ReusesDigestButReadsLatestTextAndBuildsIndependentCues()
        {
            var cache = new TriggerPlanJsonDatabase.RuntimeContentRevisionCache();
            var source = new RevisionTextLoader { Text = RuntimeRevisionSource };
            var first = new TriggerPlanJsonDatabase { CueFactory = new RevisionCueFactory() };
            var second = new TriggerPlanJsonDatabase { CueFactory = new RevisionCueFactory() };
            var reference = new TriggerPlanJsonDatabase();
            first.Load(source, "aggregate", cache);
            var original = first.ContentRevision;
            reference.Load(source, "aggregate");
            source.Text = new string(RuntimeRevisionSource.ToCharArray());
            second.Load(source, "aggregate", cache);
            Assert.That(second.ContentRevision, Is.SameAs(original).And.EqualTo(reference.ContentRevision));
            Assert.That(first.Records.Single().Plan.Cue, Is.Not.SameAs(second.Records.Single().Plan.Cue));

            source.Text = RuntimeRevisionSource.Replace("4100", "4200");
            reference.Load(source, "aggregate");
            second.Load(source, "aggregate", cache);
            Assert.That(second.Records.Single().TriggerId, Is.EqualTo(4200));
            Assert.That(second.ContentRevision, Is.EqualTo(reference.ContentRevision).And.Not.EqualTo(original));
            source.Text = RuntimeRevisionSource;
            second.Load(source, "aggregate", cache);
            Assert.That(second.ContentRevision, Is.EqualTo(original).And.Not.SameAs(original));
            Assert.That(source.Reads, Is.EqualTo(6));
        }

        [Test]
        public void RuntimeRevisionCache_DoesNotPublishOrReplaceOnFailedLoad()
        {
            var cache = new TriggerPlanJsonDatabase.RuntimeContentRevisionCache();
            var source = new RevisionTextLoader { Text = RuntimeRevisionSource };
            var factory = new RevisionCueFactory();
            var database = new TriggerPlanJsonDatabase { CueFactory = factory };
            database.Load(source, "aggregate", cache);
            var revision = database.ContentRevision;
            var mutation = database.MutationVersion;
            factory.Fail = true;
            Assert.Throws<InvalidOperationException>(() => database.Load(source, "aggregate", cache));
            source.Text = RuntimeRevisionSource.Replace("4100", "4200");
            Assert.Throws<InvalidOperationException>(() => database.Load(source, "aggregate", cache));
            source.Text = "{malformed";
            Assert.Throws<InvalidOperationException>(() => database.Load(source, "aggregate", cache));
            Assert.That(database.ContentRevision, Is.SameAs(revision));
            Assert.That(database.MutationVersion, Is.EqualTo(mutation));
            Assert.That(database.Records.Single().TriggerId, Is.EqualTo(4100));
            factory.Fail = false;
            source.Text = RuntimeRevisionSource;
            database.Load(source, "aggregate", cache);
            Assert.That(database.ContentRevision, Is.SameAs(revision));
        }

        [Test]
        public void RuntimeRevisionCache_BypassesOversizedOrSourceDocumentsAndCustomSettings()
        {
            var cache = new TriggerPlanJsonDatabase.RuntimeContentRevisionCache();
            var source = new RevisionTextLoader { Text = RuntimeRevisionSource };
            var database = new TriggerPlanJsonDatabase();
            database.Load(source, "aggregate", cache);
            var original = database.ContentRevision;

            var previousSettings = JsonConvert.DefaultSettings;
            try
            {
                JsonConvert.DefaultSettings = () => new JsonSerializerSettings();
                database.Load(source, "aggregate", cache);
                Assert.That(database.ContentRevision, Is.EqualTo(original).And.Not.SameAs(original));
            }
            finally { JsonConvert.DefaultSettings = previousSettings; }

            AssertBypassed(new string(' ', TriggerPlanJsonDatabase.RuntimeContentRevisionCache.MaxSourceLength) + RuntimeRevisionSource);
            AssertBypassed("{\"format\":\"source\",\"triggers\":[]}");
            source.Text = RuntimeRevisionSource;
            database.Load(source, "aggregate", cache);
            Assert.That(database.ContentRevision, Is.SameAs(original));

            void AssertBypassed(string text)
            {
                source.Text = text;
                database.Load(source, "aggregate", cache);
                var revision = database.ContentRevision;
                database.Load(source, "aggregate", cache);
                Assert.That(database.ContentRevision, Is.EqualTo(revision).And.Not.SameAs(revision));
            }
        }

        private sealed class RevisionTextLoader : TriggerPlanJsonDatabase.ITextLoader
        {
            public string Text;
            public int Reads;

            public bool TryLoad(string id, out string text)
            {
                Reads++;
                text = Text;
                return true;
            }
        }

        private sealed class RevisionCueFactory : TriggerPlanJsonDatabase.ICueFactory
        {
            public bool Fail;

            public ITriggerCue Create(in TriggerCueDescriptor descriptor) => Fail
                ? throw new InvalidOperationException("Cue construction failed") : new RevisionCue();
        }

        private sealed class RevisionCue : ITriggerCue
        {
            public void OnConditionPassed(in TriggerCueContext context) { }
            public void OnConditionFailed(in TriggerCueContext context) { }
            public void OnBeforeAction(in TriggerCueContext context, int actionIndex) { }
            public void OnExecuted(in TriggerCueContext context) { }
            public void OnInterrupted(in TriggerCueContext context) { }
            public void OnSkipped(in TriggerCueContext context) { }
        }

        [Test]
        public void CanonicalRevision_PreservesLegacyRendering()
        {
            var values = new JArray(JValue.CreateNull(), "文本😃\u2028\u2029\r\n\t\"\\", true,
                new JValue(1.125m), new JValue(-0.0d), new JValue(double.PositiveInfinity),
                new JValue(new DateTimeOffset(2026, 11, 29, 22, 0, 0, TimeSpan.FromHours(8))),
                new JRaw("{\"z\":0,\"a\":1}"));
            var first = new JObject
            {
                ["文\""] = values,
                ["a"] = new JObject { ["z"] = 2, ["Z"] = 1 },
                ["A"] = new JArray(1, 2)
            };
            var second = new JObject
            {
                ["A"] = new JArray(1, 2),
                ["a"] = new JObject { ["Z"] = 1, ["z"] = 2 },
                ["文\""] = values.DeepClone()
            };

            var expected = CanonicalizeLegacy(first).ToString(Formatting.None);
            Assert.That(TriggerPlanJsonDatabase.RenderCanonicalRevision(first), Is.EqualTo(expected));
            Assert.That(TriggerPlanJsonDatabase.RenderCanonicalRevision(second), Is.EqualTo(expected));
            second["A"] = new JArray(2, 1);
            var reordered = TriggerPlanJsonDatabase.RenderCanonicalRevision(second);
            Assert.That(reordered, Is.EqualTo(CanonicalizeLegacy(second).ToString(Formatting.None)));
            Assert.That(reordered, Is.Not.EqualTo(expected));
        }

        [Test]
        public void ContentRevision_LoadFromJsonMatchesLegacyDigest()
        {
            const string json = "{\"FormatVersion\":1,\"Triggers\":[{\"TriggerId\":4100,\"EventName\":\"test:revision\"}]," +
                "\"Strings\":{\"9\":null,\"8\":\"文本\\\"\\n\"}}";
            var parsed = new TriggerPlanJsonParser().Parse(json, "revision-test");
            Assert.That(parsed.Success, Is.True);
            var database = new TriggerPlanJsonDatabase();
            database.LoadFromJson(json, "revision-test");
            Assert.That(database.ContentRevision, Is.EqualTo(LegacyRevision(JToken.FromObject(parsed.Dto, new JsonSerializer()))));
        }

        [Test]
        public void ContentRevision_DirectoryAndMutationsMatchLegacyDigest()
        {
            var source = new OrderedRevisionRules();
            var loader = new TriggerPlanDirectoryLoader(source);
            var first = loader.LoadDirectory("rules");
            var firstRevision = LegacyRulesRevision("first");
            Assert.That(first.ContentRevision, Is.EqualTo(firstRevision));
            Assert.That(first.TryGetString(4100, out var firstValue), Is.True);
            Assert.That(firstValue, Is.EqualTo("first"));

            source.Reverse = true;
            var second = loader.LoadDirectory("rules");
            var secondRevision = LegacyRulesRevision("last");
            Assert.That(second.ContentRevision, Is.EqualTo(secondRevision).And.Not.EqualTo(firstRevision));
            Assert.That(second.TryGetString(4100, out var secondValue), Is.True);
            Assert.That(secondValue, Is.EqualTo("last"));

            var keep = loader.LoadDirectory("rules");
            keep.MergeFrom(first, replaceExisting: false);
            Assert.That(keep.ContentRevision, Is.EqualTo(LegacyRevision(new JArray(secondRevision, firstRevision, false))));
            var replaceRevision = LegacyRevision(new JArray(secondRevision, firstRevision, true));
            second.MergeFrom(first, replaceExisting: true);
            Assert.That(second.ContentRevision, Is.EqualTo(replaceRevision));
            second.AddString(4100, "文本\"\n");
            Assert.That(second.ContentRevision, Is.EqualTo(LegacyRevision(new JArray(replaceRevision, 4100, "文本\"\n", true))));
        }

        private static string LegacyRulesRevision(string value) => LegacyRevision(JToken.FromObject(
            new TriggerPlanJsonDatabase.TriggerPlanDatabaseDto
            {
                FormatVersion = 1,
                Triggers = new List<TriggerPlanJsonDatabase.TriggerPlanDto>(),
                Strings = new Dictionary<int, string> { [4100] = value },
                Blackboards = new List<BlackboardInitializationPlan>()
            }, new JsonSerializer()));

        private static string LegacyRevision(JToken value)
        {
            using var hash = SHA256.Create();
            var bytes = Encoding.UTF8.GetBytes(CanonicalizeLegacy(value).ToString(Formatting.None));
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", string.Empty);
        }

        private static JToken CanonicalizeLegacy(JToken value)
        {
            if (value is JObject obj)
                return new JObject(obj.Properties().OrderBy(property => property.Name, StringComparer.Ordinal)
                    .Select(property => new JProperty(property.Name, CanonicalizeLegacy(property.Value))));
            if (value is JArray array) return new JArray(array.Select(CanonicalizeLegacy));
            return value;
        }

        private sealed class OrderedRevisionRules : IFileSystemTextLoader
        {
            public bool Reverse { get; set; }

            public IEnumerable<string> GetFiles(string directory, string pattern) =>
                Reverse ? new[] { "a.json", "z.json" } : new[] { "z.json", "a.json" };

            public bool TryLoad(string id, out string text)
            {
                text = id == "a.json" ? "{\"FormatVersion\":1,\"Triggers\":[],\"Strings\":{\"4100\":\"first\"}}"
                    : "{\"FormatVersion\":1,\"Triggers\":[],\"Strings\":{\"4100\":\"last\"}}";
                return true;
            }
        }

        /// <summary>
        /// 加载不执行语义校验；宿主在提交候选前显式检查执行根。
        /// </summary>
        [Test]
        public void Validate_RejectsTimelineActionInsideJsonExecutionRoot()
        {
            var triggerId = 4101;
            var actionId = StableStringId.Get("test:validating_json_execution_root:timeline_action");
            var json = $@"
{{
  ""FormatVersion"": 1,
  ""Triggers"": [
    {{
      ""TriggerId"": {triggerId},
      ""EventName"": ""test:validating_json_execution_root:event:timeline_action"",
      ""ExecutionRoot"": {{
        ""Kind"": ""Action"",
        ""Action"": {{
          ""ActionId"": {actionId},
          ""ScheduleMode"": ""Timeline"",
          ""MaxExecutions"": -1
        }}
      }}
    }}
  ]
}}";
            const string source = "json-execution-root-timeline-test";
            var database = new TriggerPlanJsonDatabase();
            Assert.DoesNotThrow(() => database.LoadFromJson(json, source));
            Assert.That(database.TryGetRecordByTriggerId(triggerId, out var record), Is.True);
            Assert.That(record.ExecutionRoot, Is.Not.Null);
            var entries = new[] { ToValidationEntry(record, source) };
            var result = TriggerPlanValidation.ValidateRuntimeBoundary(entries);

            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors, Has.Some.Matches<ValidationIssue>(issue => issue.Code == ValidationErrorCodes.UNSUPPORTED_ACTION_SCHEDULE));
            Assert.Throws<TriggerValidationException>(() => TriggerPlanValidation.ThrowIfInvalidRuntimeBoundary(entries, source));
        }

        [Test]
        public void Validate_WarnsForEmptyCompositeJsonExecutionRoot()
        {
            var triggerId = 4102;
            var json = $@"
{{
  ""FormatVersion"": 1,
  ""Triggers"": [
    {{
      ""TriggerId"": {triggerId},
      ""EventName"": ""test:validating_json_execution_root:event:empty_sequence"",
      ""ExecutionRoot"": {{
        ""Kind"": ""Sequence"",
        ""Children"": []
      }}
    }}
  ]
}}";
            const string source = "json-execution-root-empty-sequence-test";
            var database = new TriggerPlanJsonDatabase();
            database.LoadFromJson(json, source);
            Assert.That(database.TryGetRecordByTriggerId(triggerId, out var record), Is.True);
            Assert.That(record.ExecutionRoot, Is.Not.Null);
            var result = TriggerPlanValidation.ValidateRuntimeBoundary(new[] { ToValidationEntry(record, source) });

            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Warnings, Has.Some.Matches<ValidationIssue>(issue => issue.Code == ValidationErrorCodes.EMPTY_EXECUTION_NODE));
        }

        private static TriggerPlanEntry<object> ToValidationEntry(TriggerPlanJsonDatabase.Record record, string source)
        {
            return new TriggerPlanEntry<object>(new EventKey<object>(record.EventId), record.Plan,
                id: record.TriggerId.ToString(), source: source, executionRoot: record.ExecutionRoot);
        }

        [Test]
        public void LoadFromJson_ConvertsScheduledExecutionRoot()
        {
            var json = @"
{
  ""FormatVersion"": 1,
  ""Triggers"": [
    {
      ""TriggerId"": 4103,
      ""EventName"": ""test:validating_json_execution_root:event:scheduled"",
      ""ExecutionRoot"": {
        ""Kind"": ""Scheduled"",
        ""ScheduleMode"": ""Periodic"",
        ""IntervalMs"": 125,
        ""MaxExecutions"": 4,
        ""CanBeInterrupted"": false,
        ""Children"": [ { ""Kind"": ""Succeed"" } ]
      }
    }
  ]
}";
            var database = new TriggerPlanJsonDatabase();

            database.LoadFromJson(json, "scheduled-execution-root-test");

            Assert.That(database.TryGetExecutionRootByTriggerId(4103, out var root), Is.True);
            Assert.That(root, Is.TypeOf<ScheduledTriggerPlanExecutable>());
            var scheduled = (ScheduledTriggerPlanExecutable)root;
            Assert.That(scheduled.ScheduleMode, Is.EqualTo(EScheduleMode.Periodic));
            Assert.That(scheduled.IntervalMs, Is.EqualTo(125f));
            Assert.That(scheduled.MaxExecutions, Is.EqualTo(4));
            Assert.That(scheduled.CanBeInterrupted, Is.False);
            Assert.That(scheduled.Child, Is.Not.Null);
        }

        [Test]
        public void LoadFromJson_AcceptsSourceTriggerArrayRoot()
        {
            var actionId = StableStringId.Get("test:array_source_root:debug");
            var json = $@"
[
  {{
    ""id"": 4201,
    ""event"": ""test:array_source_root:event"",
    ""enabled"": true,
    ""actions"": [
      {{ ""type"": ""debug_log"", ""id"": {actionId} }}
    ]
  }}
]";
            var database = new TriggerPlanJsonDatabase();

            database.LoadFromJson(json, "array-source-root-test");

            Assert.That(database.TryGetPlanByTriggerId(4201, out var plan), Is.True);
            Assert.That(plan.Actions, Has.Length.EqualTo(1));
        }

        [Test]
        public void LoadFromJson_ResolvesTemplateBindingsInFallbackExecutionRoot()
        {
            var actionId = StableStringId.Get("test:template_execution_root:debug");
            var json = $@"
{{
  ""FormatVersion"": 1,
  ""Triggers"": [
    {{
      ""TriggerId"": 4202,
      ""EventName"": ""test:template_execution_root:event"",
      ""Template"": {{
        ""TemplateId"": ""template.debug"",
        ""Bindings"": {{
          ""message"": {{ ""Kind"": ""Const"", ""ConstValue"": 7.0 }}
        }}
      }},
      ""Actions"": [
        {{
          ""ActionId"": {actionId},
          ""Arity"": 1,
          ""Args"": {{
            ""message"": {{ ""Kind"": ""TemplateParam"", ""Key"": ""message"" }}
          }}
        }}
      ]
    }}
  ]
}}";
            var database = new TriggerPlanJsonDatabase();

            Assert.DoesNotThrow(() => database.LoadFromJson(json, "template-execution-root-test"));
            Assert.That(database.TryGetExecutionRootByTriggerId(4202, out var root), Is.True);
            Assert.That(root, Is.Not.Null);
        }

        [Test]
        public void LoadFromJson_InitializesDeclaredBlackboards()
        {
            var boardId = BlackboardIdMapper.BoardId("skill");
            var keyId = BlackboardIdMapper.KeyId("skill.hitCount");
            var json = $@"
{{
  ""FormatVersion"": 1,
  ""Triggers"": [],
  ""Blackboards"": [
    {{
      ""BoardId"": {boardId},
      ""Name"": ""skill"",
      ""Scope"": ""global"",
      ""Keys"": [
        {{ ""KeyId"": {keyId}, ""Name"": ""skill.hitCount"", ""Type"": ""Int"", ""IntValue"": 4 }}
      ]
    }}
  ]
}}";
            var database = new TriggerPlanJsonDatabase();
            database.LoadFromJson(json, "blackboard-initialization-test");
            var resolver = new DictionaryBlackboardResolver();

            database.InitializeBlackboards(resolver);

            Assert.That(database.Blackboards, Has.Count.EqualTo(1));
            Assert.That(resolver.TryResolve(boardId, out var board), Is.True);
            Assert.That(board.TryGetInt(keyId, out var value), Is.True);
            Assert.That(value, Is.EqualTo(4));
        }

        [Test]
        public void OwnerBlackboardStore_IsolatesOwnersAndFallsBackToGlobal()
        {
            var localBoardId = BlackboardIdMapper.BoardId("local.module:test");
            var localKeyId = BlackboardIdMapper.KeyId("hitCount");
            var globalBoardId = BlackboardIdMapper.BoardId("global");
            var globalKeyId = BlackboardIdMapper.KeyId("match.round");
            var globalResolver = new DictionaryBlackboardResolver();
            var globalBoard = new DictionaryBlackboard();
            globalBoard.SetInt(globalKeyId, 7);
            globalResolver.Register(globalBoardId, globalBoard);
            var store = new OwnerBlackboardStore(globalResolver);
            store.Configure(new[]
            {
                new BlackboardInitializationPlan
                {
                    BoardId = localBoardId,
                    Scope = BlackboardInitializationScopes.Owner,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey
                        {
                            KeyId = localKeyId,
                            Type = BlackboardKeyType.Int,
                            IntValue = 3
                        }
                    }
                }
            });

            var first = store.GetOrCreate(101);
            var second = store.GetOrCreate(202);
            Assert.That(first.TryResolve(localBoardId, out var firstLocal), Is.True);
            Assert.That(second.TryResolve(localBoardId, out var secondLocal), Is.True);
            firstLocal.SetInt(localKeyId, 11);

            Assert.That(firstLocal.TryGetInt(localKeyId, out var firstValue), Is.True);
            Assert.That(secondLocal.TryGetInt(localKeyId, out var secondValue), Is.True);
            Assert.That(firstValue, Is.EqualTo(11));
            Assert.That(secondValue, Is.EqualTo(3));
            Assert.That(first.TryResolve(globalBoardId, out var firstGlobal), Is.True);
            Assert.That(second.TryResolve(globalBoardId, out var secondGlobal), Is.True);
            Assert.That(firstGlobal, Is.SameAs(globalBoard));
            Assert.That(secondGlobal, Is.SameAs(globalBoard));
        }

        [Test]
        public void OwnerBlackboardStore_ReleaseAndRecreateRestoresDefaults()
        {
            var boardId = BlackboardIdMapper.BoardId("local.trigger:test:1");
            var keyId = BlackboardIdMapper.KeyId("count");
            var store = new OwnerBlackboardStore();
            store.Configure(new[]
            {
                new BlackboardInitializationPlan
                {
                    BoardId = boardId,
                    Scope = BlackboardInitializationScopes.Owner,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey { KeyId = keyId, Type = BlackboardKeyType.Int, IntValue = 2 }
                    }
                }
            });

            var first = store.GetOrCreate(9);
            first.TryResolve(boardId, out var firstBoard);
            firstBoard.SetInt(keyId, 99);
            Assert.That(store.Release(9), Is.True);

            var recreated = store.GetOrCreate(9);
            Assert.That(recreated, Is.Not.SameAs(first));
            Assert.That(recreated.TryResolve(boardId, out var recreatedBoard), Is.True);
            Assert.That(recreatedBoard.TryGetInt(keyId, out var value), Is.True);
            Assert.That(value, Is.EqualTo(2));
        }

        [Test]
        public void BlackboardMutation_SetAndAdd_PreserveDeclaredNumericType()
        {
            var boardId = BlackboardIdMapper.BoardId("local.module:test");
            var keyId = BlackboardIdMapper.KeyId("boost");
            var resolver = new DictionaryBlackboardResolver();
            BlackboardInitialization.Apply(new[]
            {
                new BlackboardInitializationPlan
                {
                    BoardId = boardId,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey
                        {
                            KeyId = keyId,
                            Type = BlackboardKeyType.Double,
                            DoubleValue = 1.5,
                            CanWrite = true
                        }
                    }
                }
            }, resolver);
            var target = new BlackboardWriteTarget(boardId, keyId, BlackboardKeyType.Double, "owner");

            Assert.That(BlackboardMutation.TrySetNumeric(resolver, in target, 4, out var setError), Is.True, setError);
            Assert.That(BlackboardMutation.TryAddNumeric(resolver, in target, 2.5, out var addError), Is.True, addError);
            Assert.That(resolver.TryResolve(boardId, out var board), Is.True);
            Assert.That(board.TryGetDouble(keyId, out var value), Is.True);
            Assert.That(value, Is.EqualTo(6.5));
        }

        [Test]
        public void BlackboardMutation_RejectsReadOnlyAndTypeMismatch()
        {
            var boardId = BlackboardIdMapper.BoardId("global");
            var keyId = BlackboardIdMapper.KeyId("match.score");
            var writableKeyId = BlackboardIdMapper.KeyId("match.multiplier");
            var resolver = new DictionaryBlackboardResolver();
            BlackboardInitialization.Apply(new[]
            {
                new BlackboardInitializationPlan
                {
                    BoardId = boardId,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey
                        {
                            KeyId = keyId,
                            Type = BlackboardKeyType.Int,
                            IntValue = 3,
                            CanWrite = false
                        },
                        new BlackboardInitializationKey
                        {
                            KeyId = writableKeyId,
                            Type = BlackboardKeyType.Int,
                            IntValue = 1,
                            CanWrite = true
                        }
                    }
                }
            }, resolver);
            var readOnly = new BlackboardWriteTarget(boardId, keyId, BlackboardKeyType.Int, "global");
            var wrongType = new BlackboardWriteTarget(boardId, writableKeyId, BlackboardKeyType.Double, "global");

            Assert.That(BlackboardMutation.TrySetNumeric(resolver, in readOnly, 8, out var readOnlyError), Is.False);
            StringAssert.Contains("read-only", readOnlyError);
            Assert.That(BlackboardMutation.TrySetNumeric(resolver, in wrongType, 8, out var typeError), Is.False);
            StringAssert.Contains("type mismatch", typeError);
        }

        [Test]
        public void BlackboardMutation_SetsBooleanAndStringValuesWithDeclaredTypes()
        {
            var boardId = BlackboardIdMapper.BoardId("local.module:typed");
            var boolKeyId = BlackboardIdMapper.KeyId("enabled");
            var stringKeyId = BlackboardIdMapper.KeyId("state");
            var resolver = new DictionaryBlackboardResolver();
            BlackboardInitialization.Apply(new[]
            {
                new BlackboardInitializationPlan
                {
                    BoardId = boardId,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey { KeyId = boolKeyId, Type = BlackboardKeyType.Bool, CanWrite = true },
                        new BlackboardInitializationKey { KeyId = stringKeyId, Type = BlackboardKeyType.String, CanWrite = true }
                    }
                }
            }, resolver);
            var boolTarget = new BlackboardWriteTarget(boardId, boolKeyId, BlackboardKeyType.Bool, "owner");
            var stringTarget = new BlackboardWriteTarget(boardId, stringKeyId, BlackboardKeyType.String, "owner");
            var boolValue = ActionArgValue.OfBool(true, "value");
            var stringValue = ActionArgValue.OfString("armed", "value");

            Assert.That(BlackboardMutation.TrySetValue(resolver, in boolTarget, in boolValue, out var boolError), Is.True, boolError);
            Assert.That(BlackboardMutation.TrySetValue(resolver, in stringTarget, in stringValue, out var stringError), Is.True, stringError);
            Assert.That(resolver.TryResolve(boardId, out var board), Is.True);
            Assert.That(board.TryGetBool(boolKeyId, out var boolResult), Is.True);
            Assert.That(boolResult, Is.True);
            Assert.That(board.TryGetString(stringKeyId, out var stringResult), Is.True);
            Assert.That(stringResult, Is.EqualTo("armed"));

            Assert.That(BlackboardMutation.TrySetValue(resolver, in boolTarget, in stringValue, out var mismatchError), Is.False);
            StringAssert.Contains("type mismatch", mismatchError);
        }

        [Test]
        public void OwnerBlackboardStore_SnapshotRoundTripsTypedValuesAndJson()
        {
            var boardId = BlackboardIdMapper.BoardId("local.snapshot");
            var intKeyId = BlackboardIdMapper.KeyId("count");
            var boolKeyId = BlackboardIdMapper.KeyId("enabled");
            var floatKeyId = BlackboardIdMapper.KeyId("ratio");
            var doubleKeyId = BlackboardIdMapper.KeyId("score");
            var stringKeyId = BlackboardIdMapper.KeyId("state");
            var store = new OwnerBlackboardStore();
            store.Configure(new[]
            {
                new BlackboardInitializationPlan
                {
                    BoardId = boardId,
                    Scope = BlackboardInitializationScopes.Owner,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey { KeyId = intKeyId, Type = BlackboardKeyType.Int, IntValue = 1 },
                        new BlackboardInitializationKey { KeyId = boolKeyId, Type = BlackboardKeyType.Bool, BoolValue = false },
                        new BlackboardInitializationKey { KeyId = floatKeyId, Type = BlackboardKeyType.Float, FloatValue = 1.5f },
                        new BlackboardInitializationKey { KeyId = doubleKeyId, Type = BlackboardKeyType.Double, DoubleValue = 2.5d },
                        new BlackboardInitializationKey { KeyId = stringKeyId, Type = BlackboardKeyType.String, StringValue = "idle" }
                    }
                }
            });

            var resolver = store.GetOrCreate(77);
            Assert.That(resolver.TryResolve(boardId, out var board), Is.True);
            board.SetInt(intKeyId, 9);
            board.SetBool(boolKeyId, true);
            board.SetFloat(floatKeyId, 3.25f);
            board.SetDouble(doubleKeyId, 6.5d);
            board.SetString(stringKeyId, "armed");

            Assert.That(store.TryCaptureSnapshot(77, out var snapshot, out var captureError), Is.True, captureError);
            var json = BlackboardSnapshotJsonCodec.Serialize(snapshot);
            var restoredSnapshot = BlackboardSnapshotJsonCodec.DeserializeSnapshot(json);
            board.SetInt(intKeyId, -1);
            board.SetBool(boolKeyId, false);
            board.SetFloat(floatKeyId, -1f);
            board.SetDouble(doubleKeyId, -1d);
            board.SetString(stringKeyId, "broken");

            Assert.That(store.TryRestoreSnapshot(77, restoredSnapshot, out var restoreError), Is.True, restoreError);
            Assert.That(board.TryGetInt(intKeyId, out var intValue) && intValue == 9, Is.True);
            Assert.That(board.TryGetBool(boolKeyId, out var boolValue) && boolValue, Is.True);
            Assert.That(board.TryGetFloat(floatKeyId, out var floatValue) && floatValue == 3.25f, Is.True);
            Assert.That(board.TryGetDouble(doubleKeyId, out var doubleValue) && doubleValue == 6.5d, Is.True);
            Assert.That(board.TryGetString(stringKeyId, out var stringValue) && stringValue == "armed", Is.True);
        }

        [Test]
        public void OwnerBlackboardStore_SnapshotExcludesGlobalFallbackAndRequiresExistingOwner()
        {
            var localBoardId = BlackboardIdMapper.BoardId("local.snapshot.scope");
            var localKeyId = BlackboardIdMapper.KeyId("local");
            var globalBoardId = BlackboardIdMapper.BoardId("global.snapshot.scope");
            var globalKeyId = BlackboardIdMapper.KeyId("global");
            var globalResolver = new DictionaryBlackboardResolver();
            var global = new DictionaryBlackboard();
            global.DefineKey(globalKeyId, BlackboardKeyType.Int);
            global.SetInt(globalKeyId, 42);
            globalResolver.Register(globalBoardId, global);
            var store = new OwnerBlackboardStore(globalResolver);
            store.Configure(new[]
            {
                new BlackboardInitializationPlan
                {
                    BoardId = localBoardId,
                    Scope = BlackboardInitializationScopes.Owner,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey { KeyId = localKeyId, Type = BlackboardKeyType.Int, IntValue = 1 }
                    }
                }
            });

            var ownerResolver = store.GetOrCreate(88);
            Assert.That(store.TryCaptureSnapshot(88, out var snapshot, out var captureError), Is.True, captureError);
            Assert.That(snapshot.Boards, Has.Count.EqualTo(1));
            Assert.That(snapshot.Boards[0].BoardId, Is.EqualTo(localBoardId));

            Assert.That(store.Release(88), Is.True);
            Assert.That(store.TryRestoreSnapshot(88, snapshot, out var missingOwnerError), Is.False);
            StringAssert.Contains("resolver was not found", missingOwnerError);
            Assert.That(ownerResolver.TryResolve(globalBoardId, out var fallback), Is.True);
            Assert.That(fallback, Is.SameAs(global));
        }

        [Test]
        public void OwnerBlackboardStore_SnapshotRejectsVersionOrSchemaMismatchWithoutChangingState()
        {
            var boardId = BlackboardIdMapper.BoardId("local.snapshot.validation");
            var keyId = BlackboardIdMapper.KeyId("value");
            var store = new OwnerBlackboardStore();
            store.Configure(new[]
            {
                new BlackboardInitializationPlan
                {
                    BoardId = boardId,
                    Scope = BlackboardInitializationScopes.Owner,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey { KeyId = keyId, Type = BlackboardKeyType.Int, IntValue = 5 }
                    }
                }
            });
            var resolver = store.GetOrCreate(99);
            Assert.That(resolver.TryResolve(boardId, out var board), Is.True);
            board.SetInt(keyId, 7);
            Assert.That(store.TryCaptureSnapshot(99, out var snapshot, out _), Is.True);

            snapshot.Version = BlackboardSnapshot.CurrentVersion + 1;
            Assert.That(store.TryRestoreSnapshot(99, snapshot, out var versionError), Is.False);
            StringAssert.Contains("Unsupported Blackboard snapshot version", versionError);
            Assert.That(board.TryGetInt(keyId, out var afterVersion) && afterVersion == 7, Is.True);

            snapshot.Version = BlackboardSnapshot.CurrentVersion;
            var mismatchedEntry = snapshot.Boards[0].Entries[0];
            mismatchedEntry.Type = BlackboardKeyType.String;
            snapshot.Boards[0].Entries[0] = mismatchedEntry;
            Assert.That(store.TryRestoreSnapshot(99, snapshot, out var schemaError), Is.False);
            StringAssert.Contains("type mismatch", schemaError);
            Assert.That(board.TryGetInt(keyId, out var afterSchema) && afterSchema == 7, Is.True);
        }

        [Test]
        public void OwnerBlackboardStore_ValidatesEveryBoardBeforeRestoringAnyBoard()
        {
            var firstBoardId = BlackboardIdMapper.BoardId("local.snapshot.atomic.first");
            var secondBoardId = BlackboardIdMapper.BoardId("local.snapshot.atomic.second");
            var firstKeyId = BlackboardIdMapper.KeyId("first");
            var secondKeyId = BlackboardIdMapper.KeyId("second");
            var store = new OwnerBlackboardStore();
            store.Configure(new[]
            {
                new BlackboardInitializationPlan
                {
                    BoardId = firstBoardId,
                    Scope = BlackboardInitializationScopes.Owner,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey { KeyId = firstKeyId, Type = BlackboardKeyType.Int, IntValue = 1 }
                    }
                },
                new BlackboardInitializationPlan
                {
                    BoardId = secondBoardId,
                    Scope = BlackboardInitializationScopes.Owner,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey { KeyId = secondKeyId, Type = BlackboardKeyType.Int, IntValue = 2 }
                    }
                }
            });
            var resolver = store.GetOrCreate(111);
            Assert.That(resolver.TryResolve(firstBoardId, out var firstBoard), Is.True);
            Assert.That(resolver.TryResolve(secondBoardId, out var secondBoard), Is.True);
            firstBoard.SetInt(firstKeyId, 10);
            secondBoard.SetInt(secondKeyId, 20);
            Assert.That(store.TryCaptureSnapshot(111, out var snapshot, out _), Is.True);
            firstBoard.SetInt(firstKeyId, 100);
            secondBoard.SetInt(secondKeyId, 200);

            var invalidEntry = snapshot.Boards.Find(board => board.BoardId == secondBoardId).Entries[0];
            invalidEntry.Type = BlackboardKeyType.String;
            snapshot.Boards.Find(board => board.BoardId == secondBoardId).Entries[0] = invalidEntry;

            Assert.That(store.TryRestoreSnapshot(111, snapshot, out var error), Is.False);
            StringAssert.Contains("type mismatch", error);
            Assert.That(firstBoard.TryGetInt(firstKeyId, out var firstValue) && firstValue == 100, Is.True);
            Assert.That(secondBoard.TryGetInt(secondKeyId, out var secondValue) && secondValue == 200, Is.True);
        }

        [Test]
        public void NumericValueResolver_RejectsDeclaredUnreadableKey()
        {
            var boardId = BlackboardIdMapper.BoardId("global");
            var keyId = BlackboardIdMapper.KeyId("server.secret");
            var resolver = new DictionaryBlackboardResolver();
            BlackboardInitialization.Apply(new[]
            {
                new BlackboardInitializationPlan
                {
                    BoardId = boardId,
                    Keys = new System.Collections.Generic.List<BlackboardInitializationKey>
                    {
                        new BlackboardInitializationKey
                        {
                            KeyId = keyId,
                            Type = BlackboardKeyType.Double,
                            DoubleValue = 12,
                            CanRead = false,
                            CanWrite = true
                        }
                    }
                }
            }, resolver);
            var valueRef = NumericValueRef.Blackboard(boardId, keyId);
            var ctx = new ExecCtx<object>(
                null, null, null, null, resolver, null, null, null, null, default, null);

            Assert.That(NumericValueRefResolver.TryResolve(in valueRef, new object(), in ctx, out _), Is.False);
        }

        [Test]
        public void InitializeBlackboards_DoesNotMaterializeOwnerPlansInGlobalResolver()
        {
            var globalBoardId = BlackboardIdMapper.BoardId("global");
            var ownerBoardId = BlackboardIdMapper.BoardId("local.module:test");
            var json = $@"
{{
  ""FormatVersion"": 1,
  ""Triggers"": [],
  ""Blackboards"": [
    {{ ""BoardId"": {globalBoardId}, ""Scope"": ""global"", ""Keys"": [] }},
    {{ ""BoardId"": {ownerBoardId}, ""Scope"": ""owner"", ""Keys"": [] }}
  ]
}}";
            var database = new TriggerPlanJsonDatabase();
            database.LoadFromJson(json, "owner-blackboard-scope-test");
            var global = new DictionaryBlackboardResolver();
            var owners = new OwnerBlackboardStore(global);

            database.InitializeBlackboards(global);
            database.ConfigureOwnerBlackboards(owners);

            Assert.That(global.TryResolve(globalBoardId, out _), Is.True);
            Assert.That(global.TryResolve(ownerBoardId, out _), Is.False);
            Assert.That(owners.GetOrCreate(1).TryResolve(ownerBoardId, out _), Is.True);
        }

        [Test]
        public void AggregateCompiler_RejectsConflictingBlackboardInitialization()
        {
            var boardId = BlackboardIdMapper.BoardId("skill");
            var keyId = BlackboardIdMapper.KeyId("skill.hitCount");
            var first = BlackboardDocument(boardId, keyId, 1);
            var second = BlackboardDocument(boardId, keyId, 2);

            var error = Assert.Throws<System.InvalidOperationException>(() =>
                TriggerPlanAggregateCompiler.Compile(new[]
                {
                    new TriggerPlanAggregateCompiler.SourceDocument("first", first),
                    new TriggerPlanAggregateCompiler.SourceDocument("second", second)
                }));

            StringAssert.Contains("Conflicting Blackboard board ID", error.Message);
        }

        private static string BlackboardDocument(int boardId, int keyId, int value)
        {
            return $@"
{{
  ""FormatVersion"": 1,
  ""Triggers"": [],
  ""Blackboards"": [
    {{
      ""BoardId"": {boardId},
      ""Name"": ""skill"",
      ""Scope"": ""global"",
      ""Keys"": [
        {{ ""KeyId"": {keyId}, ""Name"": ""skill.hitCount"", ""Type"": ""Int"", ""IntValue"": {value} }}
      ]
    }}
  ]
}}";
        }
    }
}
