#nullable enable
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AbilityKit.HFSM.Runtime
{
    /// <summary>
    /// 描述复合状态动作树的一个节点，字段由节点类型解释。
    /// </summary>
    [Serializable]
    public sealed class CompositeActionNode
    {
        /// <summary>
        /// 同一棵动作树内唯一的节点标识，日志节点用它记录是否已经发出。
        /// </summary>
        [JsonProperty("id")] public string Id = string.Empty;
        /// <summary>
        /// 节点类型，支持顺序、并行、等待、日志和播放。
        /// </summary>
        [JsonProperty("type")] public string Type = string.Empty;
        /// <summary>
        /// 顺序或并行节点的子动作列表，按列表顺序遍历。
        /// </summary>
        [JsonProperty("actions")] public List<CompositeActionNode>? Actions;
        /// <summary>
        /// 等待节点的秒数；执行时乘步频并向上取整到整帧。
        /// </summary>
        [JsonProperty("seconds")] public decimal Seconds;
        /// <summary>
        /// 日志节点发给接收端的消息。
        /// </summary>
        [JsonProperty("message")] public string Message = string.Empty;
        /// <summary>
        /// 播放节点提交给接收端的状态名称。
        /// </summary>
        [JsonProperty("playState")] public string PlayState = string.Empty;
        /// <summary>
        /// 播放意图携带的帧数，目录校验要求非负。
        /// </summary>
        [JsonProperty("frameCount")] public int FrameCount;
        /// <summary>
        /// 播放意图的循环标记，实际播放方式由接收端决定。
        /// </summary>
        [JsonProperty("loop")] public bool Loop;
    }

    /// <summary>
    /// 将状态行为绑定键映射到一棵复合动作树。
    /// </summary>
    [Serializable]
    public sealed class CompositeActionBinding
    {
        /// <summary>
        /// 复合动作目录中的行为键，不可为空白或与其他绑定重复。
        /// </summary>
        [JsonProperty("behaviorKey")] public string BehaviorKey = string.Empty;
        /// <summary>
        /// 此行为键对应的根动作节点。
        /// </summary>
        [JsonProperty("action")] public CompositeActionNode Action = new CompositeActionNode();
    }

    /// <summary>
    /// 持有复合状态动作绑定并提供 JSON 编解码及校验。
    /// </summary>
    public sealed class CompositeActionCatalog
    {
        /// <summary>
        /// 复合动作目录格式版本；当前只接受版本一。
        /// </summary>
        [JsonProperty("schemaVersion")] public int SchemaVersion = 1;
        /// <summary>
        /// 行为键及其动作树的可变列表；读取和保存前均校验条目。
        /// </summary>
        [JsonProperty("states")] public List<CompositeActionBinding> States = new List<CompositeActionBinding>();

        /// <summary>
        /// 读取并校验目录；重复属性、未知属性或无效动作会导致失败。
        /// </summary>
        public static CompositeActionCatalog LoadJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("Composite action JSON is empty.", nameof(json));
            var token = JToken.Parse(json, new JsonLoadSettings
            {
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
            });
            var catalog = token.ToObject<CompositeActionCatalog>(JsonSerializer.Create(new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Error
            })) ?? throw new InvalidOperationException("Composite action catalog is empty.");
            catalog.Validate();
            return catalog;
        }

        /// <summary>
        /// 校验后输出带缩进的 JSON，不排序或复制动作列表。
        /// </summary>
        public string SaveJson()
        {
            Validate();
            return JsonConvert.SerializeObject(this, Formatting.Indented);
        }

        /// <summary>
        /// 按区分大小写的键返回对应的原始动作树；键不存在时抛出异常。
        /// </summary>
        public CompositeActionNode Get(string key)
        {
            foreach (var state in States)
                if (string.Equals(state.BehaviorKey, key, StringComparison.Ordinal)) return state.Action;
            throw new InvalidOperationException("Unknown composite action binding: " + key);
        }

        /// <summary>
        /// 校验版本、绑定键、节点标识、嵌套深度及节点所需字段；不执行动作。
        /// </summary>
        public void Validate()
        {
            if (SchemaVersion != 1 || States == null || States.Count == 0)
                throw new InvalidOperationException("Unsupported composite action catalog.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var state in States)
            {
                if (state == null || string.IsNullOrWhiteSpace(state.BehaviorKey) || !keys.Add(state.BehaviorKey))
                    throw new InvalidOperationException("Composite action binding keys must be unique.");
                ValidateNode(state.Action, new HashSet<string>(StringComparer.Ordinal), 0);
            }
        }

        private static void ValidateNode(CompositeActionNode node, HashSet<string> ids, int depth)
        {
            if (node == null || depth > 16 || string.IsNullOrWhiteSpace(node.Id) || !ids.Add(node.Id))
                throw new InvalidOperationException("Composite action IDs must be unique and nesting bounded.");
            switch (node.Type)
            {
                case "sequence":
                case "parallel":
                    if (node.Actions == null || node.Actions.Count == 0)
                        throw new InvalidOperationException("Composite action requires children.");
                    foreach (var child in node.Actions) ValidateNode(child, ids, depth + 1);
                    break;
                case "wait":
                    if (node.Seconds < 0 || node.Seconds > 3600m || node.Actions != null)
                        throw new InvalidOperationException("Wait seconds must be between 0 and 3600.");
                    break;
                case "log":
                    if (node.Actions != null || node.Message == null)
                        throw new InvalidOperationException("Log action requires a message.");
                    break;
                case "play":
                    if (node.Actions != null || string.IsNullOrWhiteSpace(node.PlayState) || node.FrameCount < 0)
                        throw new InvalidOperationException("Play action requires a state and non-negative frame count.");
                    break;
                default:
                    throw new InvalidOperationException("Unsupported composite action: " + node.Type);
            }
        }
    }

    /// <summary>
    /// 描述复合动作向宿主发出的日志或播放请求，不直接执行外部表现。
    /// </summary>
    public readonly struct CompositeActionIntent
    {
        /// <summary>
        /// 意图类别，当前为日志或播放。
        /// </summary>
        public readonly string Type;
        /// <summary>
        /// 生成意图的动作节点标识。
        /// </summary>
        public readonly string ActionId;
        /// <summary>
        /// 发出意图的逻辑帧。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 局部帧；日志相对状态进入，播放相对该播放节点的起点。
        /// </summary>
        public readonly int LocalFrame;
        /// <summary>
        /// 日志消息；播放意图使用空字符串。
        /// </summary>
        public readonly string Message;
        /// <summary>
        /// 播放状态名称；日志意图使用空字符串。
        /// </summary>
        public readonly string PlayState;
        /// <summary>
        /// 播放描述的帧数，日志意图使用零。
        /// </summary>
        public readonly int FrameCount;
        /// <summary>
        /// 是否请求循环播放，日志意图使用假。
        /// </summary>
        public readonly bool Loop;

        /// <summary>
        /// 保存意图字段，不执行日志或播放操作。
        /// </summary>
        public CompositeActionIntent(string type, string actionId, int frame, int localFrame,
            string message, string playState, int frameCount, bool loop)
        {
            Type = type; ActionId = actionId; Frame = frame; LocalFrame = localFrame;
            Message = message; PlayState = playState; FrameCount = frameCount; Loop = loop;
        }
    }

    /// <summary>
    /// 由宿主实现，用于接收复合状态动作的日志与播放意图。
    /// </summary>
    public interface ICompositeActionSink
    {
        /// <summary>
        /// 同步接收一个意图；回调抛出的异常会传回动作执行方。
        /// </summary>
        void OnCompositeAction(in CompositeActionIntent intent);
    }

    /// <summary>
    /// 按状态活动帧求值动作树并产生意图；每次求值提交至多一个播放意图，同一日志节点每次进入最多发一次。
    /// 播放由宿主执行，快照只保存该动作自身的进度和发出记录。
    /// </summary>
    public sealed class CompositeStateAction<TOwner> : RuntimeStateBase<TOwner>, IStateSnapshotParticipant
        where TOwner : ICompositeActionSink
    {
        private readonly CompositeActionNode _root;
        private readonly int _tickRate;
        private readonly string _hash;
        private readonly HashSet<string> _logged = new HashSet<string>(StringComparer.Ordinal);
        private int _startFrame = -1;
        private int _lastFrame = -1;
        private bool _active;

        /// <summary>
        /// 保存动作树引用和正步频，并据此计算快照匹配标识；调用方不应随后修改动作树。
        /// </summary>
        public CompositeStateAction(CompositeActionNode root, int tickRate)
        {
            if (tickRate <= 0) throw new ArgumentOutOfRangeException(nameof(tickRate));
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _tickRate = tickRate;
            var json = tickRate + ":" + JsonConvert.SerializeObject(root);
            using (var sha = SHA256.Create())
                _hash = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(json)));
        }

        /// <summary>
        /// 指示动作当前是否处于进入后、退出前的活动状态。
        /// </summary>
        public bool IsActive => _active;
        /// <summary>
        /// 返回最近一次推进相对进入时的帧偏移；未活动时返回负一，定位不更新此值。
        /// </summary>
        public int LocalFrame => _active ? _lastFrame - _startFrame : -1;
        /// <summary>
        /// 该行为生成的内部快照版本，当前为一。
        /// </summary>
        public int SnapshotVersion => 1;

        /// <summary>
        /// 重置动作时间及日志记录，在进入帧同步求值一次。
        /// </summary>
        public override void OnEnter(TOwner owner, in TickContext context)
        {
            _active = true;
            _startFrame = context.Frame;
            _lastFrame = context.Frame;
            _logged.Clear();
            Evaluate(owner, context.Frame, true);
        }

        /// <summary>
        /// 活动时按帧求值；早于最近推进帧的请求被忽略，同帧请求不会重复发出已记录的日志。
        /// </summary>
        public override void OnTick(TOwner owner, in TickContext context)
        {
            if (!_active || context.Frame < _lastFrame) return;
            _lastFrame = context.Frame;
            Evaluate(owner, context.Frame, true);
        }

        /// <summary>
        /// 将动作标为非活动，不向宿主发出额外的停止意图。
        /// </summary>
        public override void OnExit(TOwner owner, in TickContext context) => _active = false;

        /// <summary>
        /// 活动时在指定帧重新求值播放意图，不发送日志，也不改变已记录的推进帧。
        /// </summary>
        public void Seek(TOwner owner, int frame)
        {
            if (_active && frame >= _startFrame) Evaluate(owner, frame, false);
        }

        private void Evaluate(TOwner owner, int frame, bool emitLog)
        {
            var cursor = 0;
            CompositeActionIntent? playback = null;
            Execute(_root, owner, frame, frame - _startFrame, emitLog, ref cursor, ref playback);
            if (playback.HasValue)
            {
                var intent = playback.Value;
                owner.OnCompositeAction(in intent);
            }
        }

        private void Execute(CompositeActionNode node, TOwner owner, int frame, int localFrame,
            bool emitLog, ref int cursor, ref CompositeActionIntent? playback)
        {
            if (node.Type == "sequence")
            {
                foreach (var child in node.Actions!)
                    Execute(child, owner, frame, localFrame, emitLog, ref cursor, ref playback);
                return;
            }
            if (node.Type == "parallel")
            {
                foreach (var child in node.Actions!)
                {
                    var branch = cursor;
                    Execute(child, owner, frame, localFrame, emitLog, ref branch, ref playback);
                }
                return;
            }
            if (node.Type == "wait")
            {
                cursor = checked(cursor + (int)decimal.Ceiling(node.Seconds * _tickRate));
                return;
            }
            if (node.Type == "log")
            {
                if (emitLog && localFrame >= cursor && _logged.Add(node.Id))
                {
                    var intent = new CompositeActionIntent("log", node.Id, frame, localFrame,
                        node.Message, string.Empty, 0, false);
                    owner.OnCompositeAction(in intent);
                }
                return;
            }
            if (localFrame >= cursor)
                playback = new CompositeActionIntent("play", node.Id, frame, localFrame - cursor,
                    string.Empty, node.PlayState, node.FrameCount, node.Loop);
        }

        /// <summary>
        /// 将活动标记、帧位置、绑定匹配标识和已发日志节点序列化为 JSON。
        /// </summary>
        public string CaptureSnapshot() => JsonConvert.SerializeObject(new Snapshot
        {
            Hash = _hash, StartFrame = _startFrame, LastFrame = _lastFrame,
            Active = _active, Logged = new List<string>(_logged)
        });

        /// <summary>
        /// 校验版本、绑定匹配标识、帧位置和日志节点集合，失败时抛出异常且不修改行为状态。
        /// </summary>
        public void ValidateSnapshot(int version, string payload)
        {
            var state = Parse(version, payload);
            if (state.Hash != _hash || state.StartFrame < -1 || state.LastFrame < -1 ||
                (state.Active && (state.StartFrame < 0 || state.LastFrame < state.StartFrame)) ||
                state.Logged == null || new HashSet<string>(state.Logged, StringComparer.Ordinal).Count != state.Logged.Count)
                throw new InvalidOperationException("Composite action snapshot or binding differs.");
            var logIds = new HashSet<string>(StringComparer.Ordinal);
            CollectLogIds(_root, logIds);
            foreach (var id in state.Logged)
                if (!logIds.Contains(id))
                    throw new InvalidOperationException("Composite action snapshot contains an unknown log ID.");
        }

        private static void CollectLogIds(CompositeActionNode node, HashSet<string> ids)
        {
            if (node.Type == "log") ids.Add(node.Id);
            if (node.Actions == null) return;
            foreach (var child in node.Actions) CollectLogIds(child, ids);
        }

        /// <summary>
        /// 校验并恢复内部字段及已发日志记录，不重新发出动作意图。
        /// </summary>
        public void RestoreSnapshot(int version, string payload)
        {
            ValidateSnapshot(version, payload);
            var state = Parse(version, payload);
            _startFrame = state.StartFrame;
            _lastFrame = state.LastFrame;
            _active = state.Active;
            _logged.Clear();
            foreach (var id in state.Logged!) _logged.Add(id);
        }

        private static Snapshot Parse(int version, string payload)
        {
            if (version != 1 || string.IsNullOrWhiteSpace(payload))
                throw new InvalidOperationException("Unsupported composite action snapshot.");
            return JsonConvert.DeserializeObject<Snapshot>(payload)
                ?? throw new InvalidOperationException("Invalid composite action snapshot.");
        }

        /// <summary>
        /// 表示复合动作行为的内部快照载荷。
        /// </summary>
        private sealed class Snapshot
        {
            public string Hash = string.Empty;
            public int StartFrame;
            public int LastFrame;
            public bool Active;
            public List<string>? Logged;
        }
    }
}
