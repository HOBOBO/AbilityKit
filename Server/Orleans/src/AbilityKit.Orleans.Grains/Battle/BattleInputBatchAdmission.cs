using AbilityKit.Ability.Host.Extensions.Server.BattleHost;
using AbilityKit.Orleans.Contracts.Battle;
using AbilityKit.Orleans.Grains.Battle.Gameplay;

namespace AbilityKit.Orleans.Grains.Battle;

/// <summary>
/// 有界批次入队账本。只保留入队事实，执行终结仍属于运行时的原账本。
/// 调用方必须在进入此入口前核对当前受信订阅、实体归属与完整结构。
/// </summary>
internal sealed class BattleInputBatchAdmission(BattleInputAdmissionGuard guard, BattleInputSecurityOptions options)
{
    private sealed record Source(Guid Connection, Guid Generation, int Actor, int Version);
    private sealed record Receipt(int RequestedTick, int Tick, int ServerTick, string Status, BattleInputItem[] Inputs);
    private sealed class History(Source source)
    {
        internal Source Source = source;
        internal readonly Dictionary<ulong, Receipt> Receipts = new();
    }
    private readonly Dictionary<uint, History> _players = new();
    private readonly Dictionary<uint, StateSyncPreparedRecipient> _bindings = new();
    private readonly Dictionary<uint, HashSet<Guid>> _retired = new();

    internal bool Bind(StateSyncPreparedRecipient target, IStateSyncInputGenerationRuntime runtime)
    {
        var player = target.PlayerId;
        if (player == 0 || string.IsNullOrEmpty(target.BindingId) || target.SubscriptionGeneration == Guid.Empty ||
            target.ConnectionGeneration == Guid.Empty || target.InputGeneration == Guid.Empty)
            throw new InvalidOperationException("Invalid or retired StateSync input generation.");

        var existing = _bindings.TryGetValue(player, out var previous);
        if (existing && previous.InputGeneration == target.InputGeneration)
        {
            if (previous.ConnectionGeneration != target.ConnectionGeneration)
                throw new InvalidOperationException("A new connection requires a fresh input generation.");
            _bindings[player] = target;
            return false;
        }
        if (!existing && _bindings.Count >= options.MaxBattleTrackedPlayers)
            throw new InvalidOperationException("StateSync input binding capacity exceeded.");
        if (_retired.TryGetValue(player, out var retired) &&
            (retired.Contains(target.InputGeneration) || retired.Count >= options.MaxRetiredInputGenerationsPerPlayer))
            throw new InvalidOperationException("StateSync input generation retired or rotation limit reached.");
        runtime.BeginInputGeneration(player, target.ConnectionGeneration, target.InputGeneration);
        if (existing)
        {
            retired ??= _retired[player] = new HashSet<Guid>();
            retired.Add(previous.InputGeneration);
        }
        _bindings[player] = target;
        _players.Remove(player);
        guard.ResetSequences(player);
        return true;
    }

    internal void Unbind(StateSyncPreparedRecipient target)
    {
        if (!_bindings.TryGetValue(target.PlayerId, out var current) || current != target) return;
        _bindings[target.PlayerId] = current with { SubscriptionGeneration = Guid.Empty };
        Remove(target.PlayerId);
    }

    internal bool IsCurrent(BattleInputItem input) => _bindings.TryGetValue(input.PlayerId, out var current)
        ? current.SubscriptionGeneration != Guid.Empty && current.ConnectionGeneration == input.SourceConnectionGeneration &&
          current.InputGeneration == input.InputGeneration
        : input.InputGeneration == Guid.Empty;

    internal IReadOnlyList<BattleInputItem> FilterScheduled(IReadOnlyList<BattleInputItem> inputs)
    {
        for (var index = 0; index < inputs.Count; index++)
            if (!IsCurrent(inputs[index])) return inputs.Where(IsCurrent).ToArray();
        return inputs;
    }

    internal BattleInputSubmitResult Submit(int requestedTick, int currentTick, int actor, int version,
        IReadOnlyList<BattleInputItem> inputs, long nowTicks, Func<BattleInputFrameScheduleResult> schedule,
        Func<int, IReadOnlyList<BattleInputItem>, bool> enqueue)
    {
        BattleInputSubmitResult Reject(string status) => new(false, requestedTick, requestedTick, currentTick, status, string.Empty);
        if (inputs == null || inputs.Count is < 1 or > 8 || inputs[0] == null) return Reject("RejectedInvalidBatch");
        var first = inputs[0];
        if (_bindings.ContainsKey(first.PlayerId) && !IsCurrent(first)) return Reject("RejectedBatchSource");
        var source = new Source(first.SourceConnectionGeneration, first.InputGeneration, actor, version);
        if (first.PlayerId == 0 || source.Connection == Guid.Empty || source.Generation == Guid.Empty || actor <= 0 || version <= 0)
            return Reject("RejectedInvalidBatchIdentity");
        ulong previous = 0;
        foreach (var input in inputs)
        {
            if (input == null || input.PlayerId != first.PlayerId || input.SourceConnectionGeneration != source.Connection ||
                input.InputGeneration != source.Generation || input.CommandSequence == 0 || input.CommandSequence > long.MaxValue ||
                previous != 0 && input.CommandSequence != previous + 1 || input.Payload == null || input.Payload.Length > 1024)
                return Reject("RejectedInvalidBatch");
            previous = input.CommandSequence;
        }
        _players.TryGetValue(first.PlayerId, out var history);
        var newSource = history == null || history.Source != source;
        if (!newSource)
        {
            /*
             * 没有后续新输入时也回收过期回执。只丢弃载荷；原准入序号仍拒绝旧命令。
             */
            foreach (var key in history!.Receipts.Where(pair =>
                         (long)currentTick - pair.Value.ServerTick > options.ReplayWindowSize).Select(pair => pair.Key).ToArray())
                history.Receipts.Remove(key);
        }
        if (history != null && !newSource && history.Receipts.TryGetValue(first.CommandSequence, out var receipt))
        {
            if (receipt.RequestedTick != requestedTick || receipt.Inputs.Length != inputs.Count ||
                receipt.Inputs.Where((item, index) => item.CommandSequence != inputs[index].CommandSequence ||
                    item.OpCode != inputs[index].OpCode || !item.Payload!.AsSpan().SequenceEqual(inputs[index].Payload)).Any())
                return Reject("RejectedBatchContentMismatch");
            return new(true, requestedTick, receipt.Tick, receipt.ServerTick, receipt.Status, string.Empty);
        }
        var admission = guard.PrepareBatch(first.PlayerId, inputs, nowTicks,
            newSource && !_bindings.ContainsKey(first.PlayerId), out var commit);
        if (!admission.Accepted) return Reject(admission.StatusCode);
        if (history == null && _players.Count >= options.MaxBattleTrackedPlayers) return Reject("RejectedBatchCapacity");
        /*
         * 入队前复制所有数据；排帧只在全量准入通过后调用一次。
         * 不把入队结果转换成执行终结证明。
         */
        var copy = inputs.Select(input => new BattleInputItem {
            PlayerId = input.PlayerId, OpCode = input.OpCode, Payload = input.Payload!.ToArray(),
            CommandSequence = input.CommandSequence, SourceConnectionGeneration = source.Connection, InputGeneration = source.Generation
        }).ToArray();
        /*
         * 回执持有独立的内容值；后续处理器即使修改入队项也不能改写首次入队事实。
         */
        var receiptCopy = copy.Select(input => new BattleInputItem {
            PlayerId = input.PlayerId, OpCode = input.OpCode, Payload = input.Payload!.ToArray(),
            CommandSequence = input.CommandSequence, SourceConnectionGeneration = source.Connection, InputGeneration = source.Generation
        }).ToArray();
        var scheduled = schedule();
        if (!scheduled.Accepted) return Reject(scheduled.Status.ToString());
        if (!enqueue(scheduled.AcceptedFrame, copy)) return Reject(BattleResultStatusCodes.RejectedByInputBuffer);
        commit();
        if (history == null || newSource) _players[first.PlayerId] = history = new History(source);
        history.Receipts.Add(first.CommandSequence, new Receipt(requestedTick, scheduled.AcceptedFrame, currentTick,
            scheduled.Status.ToString(), receiptCopy));
        var high = inputs[^1].CommandSequence;
        foreach (var key in history.Receipts.Where(pair => high >= pair.Key && high - pair.Key >= (ulong)options.ReplayWindowSize ||
                     (long)currentTick - pair.Value.ServerTick > options.ReplayWindowSize).Select(pair => pair.Key).ToArray())
            history.Receipts.Remove(key);
        while (history.Receipts.Count > 64) history.Receipts.Remove(history.Receipts.Keys.Min());
        return new(true, requestedTick, scheduled.AcceptedFrame, currentTick, scheduled.Status.ToString(), string.Empty);
    }

    internal void Remove(uint playerId)
    {
        if (_players.TryGetValue(playerId, out var history)) history.Receipts.Clear();
    }
    internal void Clear()
    {
        _players.Clear();
        _bindings.Clear();
        _retired.Clear();
    }
}
