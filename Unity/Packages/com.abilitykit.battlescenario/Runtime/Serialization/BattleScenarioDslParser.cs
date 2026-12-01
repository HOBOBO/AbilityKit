using System;
using System.Collections.Generic;
using System.IO;
using AbilityKit.Scenario;

namespace AbilityKit.BattleScenario
{
    /// <summary>
    /// 战斗流程 DSL：文本语句 → 积木。策划/测试不拖积木时，用一行行命令描述场景，解析结果与拖积木的编译结果一致。
    /// 行语法（# 开头为注释）：
    ///   case &lt;id&gt;（仅 <see cref="ParseDocument(string,string)"/>）
    ///   scene &lt;relative-or-absolute-ref&gt;（仅 <see cref="ParseDocument(string,string)"/>）
    ///   tag &lt;value&gt; [...]（仅 <see cref="ParseDocument(string,string)"/>）
    ///   env &lt;profileId&gt;
    ///   seed &lt;integer&gt;
    ///   execution tick=&lt;hz&gt; max=&lt;ms&gt; settle=&lt;ms&gt; end=timeline|duration duration=&lt;ms&gt;
    ///   spawn &lt;alias&gt; hero=&lt;id&gt; attr=&lt;id&gt; team=&lt;id&gt; player=&lt;id&gt; pos=&lt;x,y,z&gt;
    ///   cast &lt;actor&gt; &lt;target&gt; slot=&lt;n&gt; at=&lt;ms&gt;
    ///   wait &lt;ms&gt; at=&lt;ms&gt;
    ///   obstacle &lt;pos&gt; &lt;size&gt; &lt;id&gt;
    ///   network disconnect|reconnect at=&lt;ms&gt;
    ///   network packet inbound|outbound opcode=&lt;id&gt; seq=&lt;n&gt; at=&lt;ms&gt;
    ///   network phase at=&lt;ms&gt; until=&lt;ms&gt; direction=both|inbound|outbound latency=&lt;ms&gt;
    ///   assert …（以 assert 开头的动词委托给 <see cref="AssertFactory"/>，由项目注册断言积木）
    /// </summary>
    public static class BattleScenarioDslParser
    {
        /// <summary>
        /// 由项目注册的断言动词工厂。在内置语句和显式项目工厂未处理断言动词时尝试解析。
        /// </summary>
        public static Func<string, string[], BattleBlock?>? AssertFactory { get; set; }

        /// <summary>
        /// 按源文件顺序解析积木，跳过空行和整行注释，拒绝未知动词。
        /// </summary>
        public static IReadOnlyList<BattleBlock> Parse(string text)
            => Parse(text, null);

        /// <summary>
        /// 将内置语句解析为积木；其余动词交给可选的项目工厂，仍无法识别时报告错误。
        /// </summary>
        public static IReadOnlyList<BattleBlock> Parse(
            string text, Func<string, string[], BattleBlock?>? projectFactory)
        {
            var blocks = new List<BattleBlock>();
            ParseLines(text, blocks.Add, projectFactory);
            return blocks;
        }

        /// <summary>
        /// 将用例元数据和积木解析为分区文档；输入错误包含从一开始计数的源文本行号。
        /// </summary>
        public static BattleScenarioDocument ParseDocument(string caseId, string text)
            => ParseDocument(caseId, text, null);

        /// <summary>
        /// 解析用例文档，并将未识别的内置语句交给可选的项目积木工厂。
        /// </summary>
        public static BattleScenarioDocument ParseDocument(
            string caseId,
            string text,
            Func<string, string[], BattleBlock?>? projectFactory)
            => ParseDocument(caseId, text, projectFactory, null);

        /// <summary>
        /// 将用例文本解析为语义区；项目可提供短槽位名称与既有数字槽位的映射。
        /// 语句的参数或格式错误按源文本行号包装为参数异常，原始异常作为内部异常保留。
        /// </summary>
        public static BattleScenarioDocument ParseDocument(
            string caseId,
            string text,
            Func<string, string[], BattleBlock?>? projectFactory,
            Func<string, int?>? projectSlot)
        {
            var document = new BattleScenarioDocument { CaseId = caseId };
            ParseLines(text, document.Sections.Add, projectFactory, document, projectSlot);
            return document;
        }

        private static void ParseLines(
            string text,
            Action<BattleBlock> addBlock,
            Func<string, string[], BattleBlock?>? projectFactory,
            BattleScenarioDocument? document = null,
            Func<string, int?>? projectSlot = null)
        {
            if (string.IsNullOrWhiteSpace(text)) return;

            using var reader = new StringReader(text);
            var lineNumber = 0;
            var hasCase = false;
            while (reader.ReadLine() is { } rawLine)
            {
                lineNumber++;
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                var tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

                var verb = tokens[0].ToLowerInvariant();
                var args = tokens[1..];
                try
                {
                    if (document != null && TryParseDocumentDirective(document, verb, args, line, ref hasCase))
                        continue;

                    addBlock(ParseBlock(verb, args, line, projectFactory, projectSlot));
                }
                catch (Exception error) when (document != null && (error is ArgumentException or FormatException or OverflowException))
                {
                    throw new ArgumentException($"DSL 第 {lineNumber} 行：{error.Message}", error);
                }
            }
        }

        private static bool TryParseDocumentDirective(
            BattleScenarioDocument document, string verb, string[] args, string line, ref bool hasCase)
        {
            switch (verb)
            {
                case "case":
                    if (args.Length != 1 || hasCase) throw new ArgumentException("case requires one ID and may appear only once.");
                    document.CaseId = args[0];
                    hasCase = true;
                    return true;
                case "scene":
                    if (args.Length != 1) throw new ArgumentException($"scene requires exactly one reference: {line}");
                    if (!string.IsNullOrWhiteSpace(document.ScenarioRef))
                        throw new ArgumentException("BattleScenario DSL may declare scene only once.");
                    document.ScenarioRef = args[0];
                    return true;
                case "tag":
                    Require(args, 1, line);
                    foreach (var tag in args)
                        if (!document.Tags.Contains(tag)) document.Tags.Add(tag);
                    return true;
                default:
                    return false;
            }
        }

        private static BattleBlock ParseBlock(
            string verb, string[] args, string line,
            Func<string, string[], BattleBlock?>? projectFactory,
            Func<string, int?>? projectSlot)
        {
            switch (verb)
            {
                case "env":
                    Require(args, 1, line);
                    return new SetEnvironmentBlock { ProfileId = args[0] };

                case "seed":
                    Require(args, 1, line);
                    return new SetScenarioSeedBlock { Seed = ParseInt(args[0]) };

                case "execution":
                    return ParseExecution(args, line);

                case "spawn":
                    return ParseSpawn(args, line);

                case "cast":
                    return ParseCast(args, line, projectSlot);

                case "wait":
                    Require(args, 1, line);
                    var wait = new WaitBlock { DurationMs = ParseInt(args[0]) };
                    for (var i = 1; i < args.Length; i++)
                    {
                        var kv = SplitKeyValue(args[i]);
                        if (kv.Key == "at") wait.AtMs = ParseInt(kv.Value);
                    }
                    return wait;

                case "obstacle":
                    Require(args, 3, line);
                    return new PlaceObstacleBlock
                    {
                        ObstacleId = args[2],
                        Shape = "box",
                        Position = ParseVector(args[0]),
                        Size = ParseVector(args[1]),
                    };

                case "network":
                    return ParseNetwork(args, line);

                default:
                    var projectBlock = projectFactory?.Invoke(verb, args);
                    if (projectBlock != null) return projectBlock;
                    if (AssertFactory != null && verb.StartsWith("assert", StringComparison.Ordinal))
                    {
                        var assertion = AssertFactory(verb, args);
                        if (assertion != null) return assertion;
                    }
                    throw new ArgumentException($"Unknown BattleScenario DSL verb '{verb}': {line}");
            }
        }

        private static BattleBlock ParseExecution(string[] args, string line)
        {
            var block = new ExecutionSettingsBlock();
            foreach (var arg in args)
            {
                var kv = SplitKeyValue(arg);
                if (string.IsNullOrEmpty(kv.Value))
                    throw new ArgumentException($"Execution DSL parameter requires a value: {arg}");
                switch (kv.Key)
                {
                    case "tick":
                    case "tickrate":
                        block.TickRate = ParseInt(kv.Value);
                        break;
                    case "max":
                    case "timeout":
                    case "maxduration":
                        block.MaxDurationMs = ParseInt(kv.Value);
                        break;
                    case "settle":
                    case "settleduration":
                        block.SettleDurationMs = ParseInt(kv.Value);
                        break;
                    case "end":
                        block.EndCondition = NormalizeEndCondition(kv.Value, line);
                        break;
                    case "duration":
                        block.DurationMs = ParseInt(kv.Value);
                        break;
                    default:
                        throw new ArgumentException($"Unknown execution parameter '{kv.Key}': {line}");
                }
            }
            return block;
        }

        private static string NormalizeEndCondition(string value, string line)
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "timeline":
                case "timeline_complete":
                    return TestEndConditionKinds.TimelineComplete;
                case "duration":
                    return TestEndConditionKinds.Duration;
                default:
                    throw new ArgumentException($"Unknown execution end condition '{value}': {line}");
            }
        }

        private static BattleBlock ParseSpawn(string[] args, string line)
        {
            Require(args, 1, line);
            var block = new SpawnActorBlock { Alias = args[0] };
            for (var i = 1; i < args.Length; i++)
            {
                var kv = SplitKeyValue(args[i]);
                switch (kv.Key)
                {
                    case "hero": block.HeroId = ParseInt(kv.Value); break;
                    case "attr": block.AttributeTemplateId = ParseInt(kv.Value); break;
                    case "team": block.TeamId = ParseInt(kv.Value); break;
                    case "player": block.PlayerId = kv.Value; break;
                    case "pos": block.Position = ParseVector(kv.Value); break;
                }
            }
            return block;
        }

        private static BattleBlock ParseCast(string[] args, string line, Func<string, int?>? projectSlot)
        {
            Require(args, 2, line);
            var block = new TimelineStepBlock { Action = "cast_skill", ActorAlias = args[0] };
            var optionStart = 1;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (args[1].IndexOf('=') < 0)
            {
                var explicitSlot = Array.Exists(args, token => SplitKeyValue(token).Key == "slot" && token.IndexOf('=') >= 0);
                var namedSlot = explicitSlot ? null : projectSlot?.Invoke(args[1]);
                if (namedSlot.HasValue)
                {
                    block.Slot = namedSlot.Value;
                    seen.Add("slot");
                }
                else block.TargetAlias = args[1];
                optionStart = 2;
            }
            for (var index = optionStart; index < args.Length; index++)
            {
                var kv = SplitKeyValue(args[index]);
                if (string.IsNullOrEmpty(kv.Value) || !seen.Add(kv.Key))
                    throw new ArgumentException($"Missing or duplicate cast parameter: {args[index]}");
                switch (kv.Key)
                {
                    case "slot": block.Slot = projectSlot?.Invoke(kv.Value) ?? ParseInt(kv.Value); break;
                    case "target":
                        if (!string.IsNullOrEmpty(block.TargetAlias)) throw new ArgumentException("Cast target is already set.");
                        block.TargetAlias = kv.Value;
                        break;
                    case "at": block.AtMs = ParseInt(kv.Value.EndsWith("ms", StringComparison.OrdinalIgnoreCase) ? kv.Value[..^2] : kv.Value); break;
                    case "pos": block.Position = ParseCastVector(kv.Value); break;
                    case "dir": block.Direction = ParseCastVector(kv.Value); break;
                    default: throw new ArgumentException($"Unknown cast parameter '{kv.Key}'.");
                }
            }
            if (block.Slot < 0 || block.AtMs < 0) throw new ArgumentException("Cast slot and time cannot be negative.");
            if (optionStart == 1 && !seen.Contains("slot")) throw new ArgumentException("Cast requires slot=<number> or a project slot name.");
            return block;
        }

        private static TestVector3 ParseCastVector(string text)
        {
            var values = text.Split(',');
            if (values.Length != 3 || !float.TryParse(values[0], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var x) ||
                !float.TryParse(values[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) ||
                !float.TryParse(values[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z) ||
                float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y) || float.IsNaN(z) || float.IsInfinity(z))
                throw new ArgumentException($"Cast vector requires three finite coordinates: {text}");
            return new TestVector3(x, y, z);
        }

        private static BattleBlock ParseNetwork(string[] args, string line)
        {
            Require(args, 1, line);
            var action = args[0].ToLowerInvariant();
            if (action != "disconnect" && action != "reconnect" && action != "packet" && action != "phase")
                throw new ArgumentException($"Unknown network DSL action '{args[0]}': {line}");

            var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
            var block = new CommandBlock { Name = "network." + action, Parameters = parameters };
            var position = 1;
            if (action == "packet" && position < args.Length && args[position].IndexOf('=') < 0)
            {
                var direction = args[position++].ToLowerInvariant();
                if (direction != "inbound" && direction != "outbound")
                    throw new ArgumentException($"Invalid network packet direction '{direction}': {line}");
                parameters["direction"] = direction;
            }

            for (var i = position; i < args.Length; i++)
            {
                var kv = SplitKeyValue(args[i]);
                if (string.IsNullOrEmpty(kv.Value))
                    throw new ArgumentException($"Network DSL parameter requires a value: {args[i]}");
                if (kv.Key == "at") block.AtMs = ParseInt(kv.Value);
                else parameters[CanonicalNetworkParameter(kv.Key)] = kv.Value;
            }

            if (block.AtMs < 0) throw new ArgumentOutOfRangeException("at", "Network command time cannot be negative.");
            if (action == "packet")
            {
                if (!parameters.ContainsKey("direction")) parameters["direction"] = "inbound";
                if (!parameters.ContainsKey("opCode") || !parameters.ContainsKey("seq"))
                    throw new ArgumentException($"Network packet requires opcode and seq: {line}");
            }
            else if (action == "phase" && !parameters.ContainsKey("until"))
            {
                throw new ArgumentException($"Network phase requires until: {line}");
            }

            return block;
        }

        private static string CanonicalNetworkParameter(string key)
        {
            return key == "opcode" ? "opCode" : key;
        }

        private static (string Key, string Value) SplitKeyValue(string token)
        {
            var idx = token.IndexOf('=');
            return idx < 0
                ? (token.ToLowerInvariant(), string.Empty)
                : (token.Substring(0, idx).ToLowerInvariant(), token.Substring(idx + 1));
        }

        private static TestVector3 ParseVector(string text)
        {
            var parts = text.Split(',');
            return new TestVector3(
                ParseFloat(parts[0]),
                parts.Length > 1 ? ParseFloat(parts[1]) : 0f,
                parts.Length > 2 ? ParseFloat(parts[2]) : 0f);
        }

        private static int ParseInt(string text) => int.Parse(text);

        private static float ParseFloat(string text) => float.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        private static void Require(string[] args, int count, string line)
        {
            if (args.Length < count) throw new ArgumentException($"DSL 行参数不足：{line}");
        }
    }
}
