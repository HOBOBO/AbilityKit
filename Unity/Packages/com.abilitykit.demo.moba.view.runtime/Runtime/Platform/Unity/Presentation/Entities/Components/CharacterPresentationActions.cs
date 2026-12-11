using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Config;
using AbilityKit.HFSM.Definition;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AbilityKit.Game.Battle.Component
{
    public sealed class CharacterPresentationAction
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("type")] public string Type;
        [JsonProperty("actions")] public List<CharacterPresentationAction> Actions;
        [JsonProperty("message")] public string Message;
        [JsonProperty("seconds")] public decimal Seconds;
        [JsonProperty("animatorState")] public string AnimatorState;
        [JsonProperty("frameCount")] public int FrameCount;
        // FrameCount is authored in the model/source animation rate. A zero
        // value inherits the catalog rate for backwards compatibility.
        [JsonProperty("frameRate")] public decimal FrameRate;
        [JsonProperty("loop")] public bool Loop;
        [JsonProperty("layer")] public int Layer;
        [JsonProperty("modelId")] public int ModelId;
        [JsonProperty("animationKey")] public string AnimationKey;
    }

    public readonly struct CharacterPlaybackIntent
    {
        public readonly string Path;
        public readonly long InstanceId;
        public readonly int Frame;
        public readonly int LocalFrame;
        public readonly string ActionId;
        public readonly string AnimatorState;
        public readonly int FrameCount;
        public readonly int AuthoredFrameCount;
        public readonly float AuthoredFrameRate;
        public readonly float DurationSeconds;
        public readonly bool Loop;
        public readonly int Layer;
        public readonly int BindingVersion;

        public CharacterPlaybackIntent(string path, long instanceId, int frame, int localFrame,
            string actionId, string animatorState, int frameCount, bool loop, int layer, int bindingVersion,
            int authoredFrameCount = 0, float authoredFrameRate = 0f, float durationSeconds = 0f)
        {
            Path = path;
            InstanceId = instanceId;
            Frame = frame;
            LocalFrame = localFrame;
            ActionId = actionId;
            AnimatorState = animatorState;
            FrameCount = frameCount;
            AuthoredFrameCount = authoredFrameCount > 0 ? authoredFrameCount : frameCount;
            AuthoredFrameRate = authoredFrameRate;
            DurationSeconds = durationSeconds;
            Loop = loop;
            Layer = layer;
            BindingVersion = bindingVersion;
        }
    }

    public readonly struct CharacterLogIntent
    {
        public readonly string Path;
        public readonly long InstanceId;
        public readonly int Frame;
        public readonly string ActionId;
        public readonly string Message;

        public CharacterLogIntent(string path, long instanceId, int frame, string actionId, string message)
        {
            Path = path;
            InstanceId = instanceId;
            Frame = frame;
            ActionId = actionId;
            Message = message;
        }
    }

    public interface ICharacterPresentationSink
    {
        void OnPlay(in CharacterPlaybackIntent intent);
        void OnLog(in CharacterLogIntent intent);
    }

    public sealed class CharacterPresentationActionCatalog
    {
        public const string ResourcePath = "moba/character_view_actions";
        public const float DefaultAuthoredFrameRate = 24f;
        private readonly Dictionary<string, CharacterPresentationAction> _states =
            new Dictionary<string, CharacterPresentationAction>(StringComparer.Ordinal);
        private readonly List<VariantDto> _variants = new List<VariantDto>();
        private readonly Dictionary<string, CharacterPresentationAction> _runtimeOverrides =
            new Dictionary<string, CharacterPresentationAction>(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<int>> _variantEntityCodesByPath =
            new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        // Zero denotes the shared/headless catalog. Entity-specific variants
        // are only eligible on a catalog created for a positive entity code.
        private int _entityCode;
        private ModelAnimationCatalog _animations = new ModelAnimationCatalog();

        public int Version { get; private set; } = 1;
        public float AuthoredFrameRate { get; private set; } = DefaultAuthoredFrameRate;

        public static CharacterPresentationActionCatalog Load(ITextAssetLoader loader)
        {
            if (loader != null && loader.TryLoadText(ResourcePath, out var json) &&
                !string.IsNullOrWhiteSpace(json)) return LoadJson(json, ModelAnimationCatalog.Load(loader));
            return CreateDefault();
        }

        public static CharacterPresentationActionCatalog LoadJson(string json, ModelAnimationCatalog animations = null)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("Action catalog is empty.", nameof(json));
            var token = JToken.Parse(json, new JsonLoadSettings
            {
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
            });
            if (!(token is JObject rootToken)) throw new InvalidOperationException("Action catalog requires an object.");
            foreach (var node in rootToken.Descendants().OfType<JObject>())
                if (node.Property("animationKey") != null || node.Property("modelId") != null)
                {
                    if (node["modelId"]?.Type != JTokenType.Integer || node.Value<int>("modelId") <= 0 ||
                        node["animationKey"]?.Type != JTokenType.String ||
                        string.IsNullOrWhiteSpace(node.Value<string>("animationKey")) ||
                        new[] { "animatorState", "frameCount", "frameRate", "layer" }.Any(field => node.Property(field) != null))
                        throw new InvalidOperationException("Model animation reference must be complete and cannot mix inline animation facts.");
                }
            var dto = token.ToObject<CatalogDto>(JsonSerializer.Create(new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Error
            }));
            if (dto == null || dto.SchemaVersion != 1 || dto.States == null)
                throw new InvalidOperationException("Unsupported character presentation catalog.");
            var catalog = new CharacterPresentationActionCatalog();
            catalog._animations = animations ?? new ModelAnimationCatalog();
            catalog.AuthoredFrameRate = dto.FrameRate > 0
                ? (float)dto.FrameRate
                : DefaultAuthoredFrameRate;
            foreach (var entry in dto.States)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.Path) || entry.Action == null)
                    throw new InvalidOperationException("Character presentation state requires a path and action.");
                ValidateAction(entry.Action, new HashSet<string>(StringComparer.Ordinal));
                catalog.ValidateAnimationReferences(entry.Action);
                if (!catalog._states.TryAdd(entry.Path, Clone(entry.Action)))
                    throw new InvalidOperationException("Duplicate character presentation state path: " + entry.Path);
            }
            if (dto.Variants != null)
            {
                var keys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var variant in dto.Variants)
                {
                    if (variant == null || variant.EntityCode <= 0 ||
                        string.IsNullOrEmpty(variant.Path) || string.IsNullOrEmpty(variant.ActionId) ||
                        variant.Action == null ||
                        variant.SkillId < 0 ||
                        !keys.Add(variant.EntityCode + "/" + variant.Path + "/" + variant.ActionId + "/" + variant.SkillId))
                        throw new InvalidOperationException("Character presentation variant is invalid or duplicated.");
                    if (!catalog._states.ContainsKey(variant.Path))
                        throw new InvalidOperationException("Character presentation variant has unknown state path.");
                    ValidateAction(variant.Action, new HashSet<string>(StringComparer.Ordinal));
                    catalog.ValidateAnimationReferences(variant.Action);
                    catalog._variants.Add(variant);
                    if (!catalog._variantEntityCodesByPath.TryGetValue(variant.Path, out var entityCodes))
                    {
                        entityCodes = new HashSet<int>();
                        catalog._variantEntityCodesByPath.Add(variant.Path, entityCodes);
                    }
                    entityCodes.Add(variant.EntityCode);
                }
                foreach (var variant in catalog._variants)
                    catalog.CreateForEntityCode(variant.EntityCode);
            }
            return catalog;
        }

        public CharacterPresentationActionCatalog CreateForEntityCode(int entityCode)
        {
            if (entityCode <= 0)
            {
                // Keep the instance shared so live replacement/preview edits
                // remain visible to components using the default catalog. The
                // TryGet path below suppresses authored variants for it.
                _entityCode = 0;
                return this;
            }
            var result = new CharacterPresentationActionCatalog();
            result._entityCode = entityCode;
            result._animations = _animations;
            foreach (var entry in _states)
                result._states.Add(entry.Key, Clone(entry.Value));
            result.Version = Version;
            foreach (var entry in _runtimeOverrides)
                result._runtimeOverrides.Add(entry.Key, Clone(entry.Value));
            foreach (var entry in _variantEntityCodesByPath)
                result._variantEntityCodesByPath.Add(entry.Key, new HashSet<int>(entry.Value));
            result.AuthoredFrameRate = AuthoredFrameRate;
            foreach (var variant in _variants)
                if (variant.EntityCode == entityCode)
                    result._variants.Add(variant);
            return result;
        }

        /// <summary>
        /// Creates the action catalog view supported by a concrete HFSM
        /// definition.  The shared catalog contains actions for several
        /// actor families; unsupported paths are omitted for definitions that
        /// do not expose those states (for example a summon's compact HFSM).
        /// This keeps runtime binding generic while preserving strict
        /// validation for a catalog used directly by authoring/tests.
        /// </summary>
        public CharacterPresentationActionCatalog CreateForDefinition(StateMachineDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            var paths = new HashSet<string>(StringComparer.Ordinal);
            CollectPaths(definition, definition.RootMachineId, string.Empty, paths);
            var result = new CharacterPresentationActionCatalog
            {
                _entityCode = _entityCode,
                Version = Version,
                AuthoredFrameRate = AuthoredFrameRate
            };
            result._animations = _animations;
            foreach (var entry in _states)
                if (paths.Contains(entry.Key)) result._states.Add(entry.Key, Clone(entry.Value));
            foreach (var entry in _runtimeOverrides)
                if (paths.Contains(entry.Key.Substring(0, entry.Key.IndexOf('\u001f'))))
                    result._runtimeOverrides.Add(entry.Key, Clone(entry.Value));
            foreach (var variant in _variants)
                if (paths.Contains(variant.Path)) result._variants.Add(variant);
            foreach (var entry in _variantEntityCodesByPath)
                if (paths.Contains(entry.Key))
                    result._variantEntityCodesByPath.Add(entry.Key, new HashSet<int>(entry.Value));
            return result;
        }

        public void ValidateAgainst(StateMachineDefinition definition)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            var paths = new HashSet<string>(StringComparer.Ordinal);
            CollectPaths(definition, definition.RootMachineId, string.Empty, paths);
            foreach (var path in _states.Keys)
                if (!paths.Contains(path))
                {
                    if (_variantEntityCodesByPath.TryGetValue(path, out var entityCodes) &&
                        (_entityCode <= 0 || !entityCodes.Contains(_entityCode)))
                        continue;
                    throw new InvalidOperationException("Character presentation state path is unknown: " + path);
                }
        }

        private static void CollectPaths(StateMachineDefinition definition, string machineId,
            string prefix, HashSet<string> paths)
        {
            var machine = definition.Machines.Find(m => m.Id == machineId);
            if (machine == null) throw new InvalidOperationException("Character HFSM action references unknown machine.");
            foreach (var state in machine.States)
            {
                var path = prefix + machineId + "/" + state.Id;
                if (string.IsNullOrEmpty(state.ChildMachineId)) paths.Add(path);
                else CollectPaths(definition, state.ChildMachineId, path + "/", paths);
            }
        }

        public static CharacterPresentationActionCatalog CreateDefault()
        {
            var catalog = new CharacterPresentationActionCatalog();
            catalog._states.Add("life/alive/action/idle", Sequence("idle", Play("idle.play", "Idle", true)));
            catalog._states.Add("life/alive/action/moving", Sequence("moving", Play("moving.play", "Run", true)));
            catalog._states.Add("life/alive/action/casting", Sequence("casting",
                new CharacterPresentationAction { Id = "casting.log", Type = "log", Message = "casting" },
                new CharacterPresentationAction { Id = "attack.phase", Type = "wait", Seconds = 0.5m }));
            catalog._states.Add("life/alive/action/controlled", Sequence("controlled", Play("controlled.play", "Stun", true)));
            catalog._states.Add("life/dead", Sequence("dead", Play("dead.play", "Die", false)));
            return catalog;
        }

        internal bool TryGet(string path, out CharacterPresentationAction action) =>
            TryGet(path, 0, out action);

        /// <summary>
        /// 查询实体级绑定并解析模型动画引用；不使用技能变体、运行时覆盖或默认动作。
        /// </summary>
        public bool TryGetAuthoredVariant(int entityCode, string path, string actionId,
            out CharacterPresentationAction action)
        {
            foreach (var variant in _variants)
            {
                if (variant.EntityCode != entityCode || variant.SkillId != 0 ||
                    variant.Path != path || variant.ActionId != actionId) continue;
                action = Clone(variant.Action);
                ResolveAnimations(action);
                return true;
            }
            action = null;
            return false;
        }

        /// <summary>
        /// 按状态及技能解析当前角色的动作映射，并返回独立的动作副本，不开始播放。
        /// </summary>
        public bool TryGet(string path, int skillId, out CharacterPresentationAction action)
        {
            if (!_states.TryGetValue(path ?? string.Empty, out var root))
            {
                action = null;
                return false;
            }

            action = Clone(root);
            // A skill-specific variant overrides the entity-wide variant in the
            // same slot. Applying the generic variant first keeps the fallback
            // behavior for actions that do not declare a skill override.
            if (_entityCode > 0)
            {
                for (var pass = 0; pass < 2; pass++)
                {
                    for (var i = 0; i < _variants.Count; i++)
                    {
                        var variant = _variants[i];
                        if (!string.Equals(variant.Path, path, StringComparison.Ordinal)) continue;
                        if (pass == 0 ? variant.SkillId == 0 : skillId > 0 && variant.SkillId == skillId)
                            Replace(action, variant.ActionId, variant.Action);
                    }
                }
            }
            // Runtime replacements are local to this catalog instance and must
            // win over authored entity/skill variants. This is used by live
            // actor replacement and preview overrides.
            var runtimeKey = (path ?? string.Empty) + "\u001f" + (skillId > 0 ? skillId.ToString() : "0");
            if (!_runtimeOverrides.TryGetValue(runtimeKey, out var runtimeAction) && skillId > 0)
                _runtimeOverrides.TryGetValue((path ?? string.Empty) + "\u001f0", out runtimeAction);
            if (runtimeAction != null)
                action = Clone(runtimeAction);
            ResolveAnimations(action);
            return true;
        }

        public void ReplaceAction(string path, string actionId, CharacterPresentationAction replacement)
        {
            if (!_states.TryGetValue(path ?? string.Empty, out var root) || string.IsNullOrWhiteSpace(actionId))
                throw new InvalidOperationException("Character presentation action slot is unknown.");
            var next = Clone(root);
            if (!Replace(next, actionId, replacement))
                throw new InvalidOperationException("Character presentation action slot is unknown: " + actionId);
            ValidateAction(next, new HashSet<string>(StringComparer.Ordinal));
            ValidateAnimationReferences(next);
            _states[path] = next;
            _runtimeOverrides[path + "\u001f0"] = Clone(next);
            Version = checked(Version + 1);
        }

        private static bool Replace(CharacterPresentationAction root, string id, CharacterPresentationAction replacement)
        {
            if (root.Actions == null) return false;
            for (var i = 0; i < root.Actions.Count; i++)
            {
                if (root.Actions[i].Id == id)
                {
                    if (replacement == null) throw new ArgumentNullException(nameof(replacement));
                    var next = Clone(replacement);
                    next.Id = id;
                    root.Actions[i] = next;
                    return true;
                }
                if (Replace(root.Actions[i], id, replacement)) return true;
            }
            return false;
        }

        private static CharacterPresentationAction Clone(CharacterPresentationAction source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var copy = new CharacterPresentationAction
            {
                Id = source.Id, Type = source.Type, Message = source.Message,
                Seconds = source.Seconds, AnimatorState = source.AnimatorState,
                FrameCount = source.FrameCount, FrameRate = source.FrameRate,
                Loop = source.Loop, Layer = source.Layer,
                ModelId = source.ModelId, AnimationKey = source.AnimationKey
            };
            if (source.Actions != null)
            {
                copy.Actions = new List<CharacterPresentationAction>(source.Actions.Count);
                foreach (var child in source.Actions) copy.Actions.Add(Clone(child));
            }
            return copy;
        }

        private static void ValidateAction(CharacterPresentationAction action, HashSet<string> ids)
        {
            if (action == null || string.IsNullOrWhiteSpace(action.Id) || !ids.Add(action.Id))
                throw new InvalidOperationException("Character presentation action IDs must be unique and non-empty.");
            var reference = action.ModelId != 0 || action.AnimationKey != null;
            if (reference && (action.Type != "play" || action.ModelId <= 0 ||
                string.IsNullOrWhiteSpace(action.AnimationKey) || action.AnimatorState != null ||
                action.FrameCount != 0 || action.FrameRate != 0 || action.Layer != 0))
                throw new InvalidOperationException("Model animation reference must be complete and cannot mix inline animation facts.");
            switch (action.Type)
            {
                case "sequence":
                    if (action.Actions == null || action.Actions.Count == 0)
                        throw new InvalidOperationException("Sequence action requires children.");
                    foreach (var child in action.Actions) ValidateAction(child, ids);
                    break;
                case "wait":
                    if (action.Seconds < 0 || action.Seconds > 3600m || action.Actions != null)
                        throw new InvalidOperationException("Wait action duration must be non-negative.");
                    break;
                case "play":
                    if (action.FrameCount < 0 || action.FrameRate < 0 || action.Layer < 0 || action.Actions != null)
                        throw new InvalidOperationException("Play action frame count and layer must be non-negative.");
                    break;
                case "log":
                    if (action.Message == null || action.Actions != null)
                        throw new InvalidOperationException("Log action requires a message.");
                    break;
                default:
                    throw new InvalidOperationException("Unsupported character presentation action: " + action.Type);
            }
        }

        private void ValidateAnimationReferences(CharacterPresentationAction action)
        {
            if (action.AnimationKey != null) _animations.Get(action.ModelId, action.AnimationKey);
            if (action.Actions != null)
                foreach (var child in action.Actions) ValidateAnimationReferences(child);
        }

        private void ResolveAnimations(CharacterPresentationAction action)
        {
            if (action.AnimationKey != null)
            {
                var entry = _animations.Get(action.ModelId, action.AnimationKey);
                action.AnimatorState = entry.AnimatorState;
                action.FrameCount = entry.FrameCount;
                action.FrameRate = entry.FrameRate;
                action.Layer = entry.Layer;
            }
            if (action.Actions != null)
                foreach (var child in action.Actions) ResolveAnimations(child);
        }

        private static CharacterPresentationAction Sequence(string id, params CharacterPresentationAction[] children) =>
            new CharacterPresentationAction { Id = id, Type = "sequence", Actions = new List<CharacterPresentationAction>(children) };

        private static CharacterPresentationAction Play(string id, string state, bool loop) =>
            new CharacterPresentationAction { Id = id, Type = "play", AnimatorState = state, Loop = loop };

        private sealed class CatalogDto
        {
            [JsonProperty("schemaVersion")] public int SchemaVersion;
            [JsonProperty("frameRate")] public decimal FrameRate;
            [JsonProperty("states")] public List<StateDto> States;
            [JsonProperty("variants")] public List<VariantDto> Variants;
        }

        private sealed class StateDto
        {
            [JsonProperty("path")] public string Path;
            [JsonProperty("action")] public CharacterPresentationAction Action;
        }

        private sealed class VariantDto
        {
            [JsonProperty("entityCode")] public int EntityCode;
            [JsonProperty("skillId")] public int SkillId;
            [JsonProperty("path")] public string Path;
            [JsonProperty("actionId")] public string ActionId;
            [JsonProperty("action")] public CharacterPresentationAction Action;
        }
    }

    public sealed class CharacterPresentationActionRunner
    {
        private readonly CharacterPresentationActionCatalog _catalog;
        private readonly HashSet<string> _logged = new HashSet<string>(StringComparer.Ordinal);
        private long _instanceId;
        private int _lastPlayFrame = int.MinValue;
        private int _lastPlayVersion;
        private string _lastPlayActionId;

        public CharacterPresentationActionRunner(CharacterPresentationActionCatalog catalog) =>
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public CharacterPlaybackIntent? Evaluate(string path, long instanceId, int localFrame,
            int frame, int tickRate, ICharacterPresentationSink sink = null, int skillId = 0)
        {
            if (localFrame < 0 || tickRate <= 0) throw new ArgumentOutOfRangeException(nameof(localFrame));
            if (_instanceId != instanceId)
            {
                _instanceId = instanceId;
                _logged.Clear();
                _lastPlayFrame = int.MinValue;
            }
            if (!_catalog.TryGet(path, skillId, out var root)) return null;
            CharacterPlaybackIntent? playback = null;
            var cursor = 0;
            Execute(root, path, instanceId, localFrame, frame, tickRate, sink, ref cursor, ref playback);
            if (playback.HasValue && sink != null &&
                (frame != _lastPlayFrame || _lastPlayVersion != _catalog.Version ||
                 !string.Equals(_lastPlayActionId, playback.Value.ActionId, StringComparison.Ordinal)))
            {
                var intent = playback.Value;
                sink.OnPlay(in intent);
                _lastPlayFrame = frame;
                _lastPlayVersion = _catalog.Version;
                _lastPlayActionId = intent.ActionId;
            }
            return playback;
        }

        private void Execute(CharacterPresentationAction action, string path, long instanceId,
            int localFrame, int frame, int tickRate, ICharacterPresentationSink sink,
            ref int cursor, ref CharacterPlaybackIntent? playback)
        {
            if (action.Type == "sequence")
            {
                foreach (var child in action.Actions)
                {
                    Execute(child, path, instanceId, localFrame, frame, tickRate, sink, ref cursor, ref playback);
                    // A loop owns the remainder of this sequence until the HFSM
                    // changes state. Later actions are only reachable after a
                    // non-looping play (or wait) advances the cursor past them.
                    if (playback.HasValue && playback.Value.Loop &&
                        playback.Value.LocalFrame == localFrame - cursor)
                        return;
                }
                return;
            }
            if (action.Type == "wait")
            {
                cursor = checked(cursor + (int)decimal.Ceiling(action.Seconds * tickRate));
                return;
            }
            if (action.Type == "log")
            {
                if (cursor == localFrame && sink != null && !_logged.Contains(action.Id))
                {
                    var intent = new CharacterLogIntent(path, instanceId, frame, action.Id, action.Message);
                    sink.OnLog(in intent);
                    _logged.Add(action.Id);
                }
                return;
            }
            var authoredRate = action.FrameRate > 0
                ? (float)action.FrameRate
                : _catalog.AuthoredFrameRate;
            var logicalFrameCount = ToLogicalFrameCount(action.FrameCount, authoredRate, tickRate);
            if (cursor <= localFrame)
                playback = new CharacterPlaybackIntent(path, instanceId, frame, localFrame - cursor,
                    action.Id, action.AnimatorState, logicalFrameCount, action.Loop,
                    action.Layer, _catalog.Version, action.FrameCount, authoredRate,
                    action.FrameCount > 0 && authoredRate > 0
                        ? action.FrameCount / authoredRate
                        : 0f);
            // A non-looping play owns its authored frame span in the sequence.
            // Looping plays hold the current action until the HFSM changes state.
            if (!action.Loop && logicalFrameCount > 0)
                cursor = checked(cursor + logicalFrameCount);
        }

        private static int ToLogicalFrameCount(int authoredFrameCount, float authoredRate, int tickRate)
        {
            if (authoredFrameCount <= 0) return authoredFrameCount;
            if (authoredRate <= 0f || tickRate <= 0) return authoredFrameCount;
            var logical = (double)authoredFrameCount * tickRate / authoredRate;
            if (logical >= int.MaxValue) return int.MaxValue;
            return Math.Max(1, (int)Math.Ceiling(logical - 1e-9));
        }
    }
}
