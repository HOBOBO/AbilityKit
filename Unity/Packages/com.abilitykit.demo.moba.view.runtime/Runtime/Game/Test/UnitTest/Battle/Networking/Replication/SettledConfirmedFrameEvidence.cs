using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.StateSync;

namespace AbilityKit.Game.Test.UnitTest
{
    /// <summary>
    /// 无头帧同步专项的有限字段账本。只冻结由驱动及接收器共同确认的帧，
    /// 不把尚未确认的预测或表现投影写成确认状态。
    /// </summary>
    internal sealed class SettledConfirmedFrameEvidence
    {
        private const int Capacity = 120;
        private readonly Dictionary<int, Dictionary<string, string>> _pending = new();
        private readonly Action<Row> _emit;
        private int _confirmed;
        private int _predicted;
        private bool _faulted;

        internal SettledConfirmedFrameEvidence(int confirmed, int predicted, Action<Row> emit)
        {
            _confirmed = confirmed;
            _predicted = predicted;
            _emit = emit;
        }

        internal sealed class Row
        {
            public int Frame;
            public int Predicted;
            public int Consumed;
            public string Status;
            public Dictionary<string, string> Fields;
        }

        internal void Observe(int confirmed, int predicted, int consumed, bool ticked,
            Func<int, Dictionary<string, string>> capture)
        {
            if (_faulted) return;
            if (confirmed != consumed || confirmed < _confirmed || confirmed > predicted)
            {
                _pending.Clear();
                _faulted = true;
                _emit(new Row { Frame = confirmed, Predicted = predicted, Consumed = consumed, Status = "ConfirmationGateMismatch" });
                return;
            }

            if (predicted < _predicted || ticked && predicted == _predicted)
                foreach (var frame in _pending.Keys.Where(frame => frame >= predicted).ToArray()) _pending.Remove(frame);
            if (ticked || confirmed > _confirmed && confirmed == predicted)
                _pending[predicted] = capture(predicted);

            foreach (var frame in _pending.Keys.Where(frame => frame < predicted - Capacity).ToArray()) _pending.Remove(frame);
            for (var frame = _confirmed + 1; frame <= confirmed; frame++)
            {
                _pending.TryGetValue(frame, out var fields);
                _emit(new Row
                {
                    Frame = frame, Predicted = predicted, Consumed = consumed,
                    Status = fields == null ? "MissingFrameObservation" : frame == predicted
                        ? (ticked ? "ExecutedAtConfirmation" : "CurrentWorldAtConfirmation") : "ConfirmedPredictionHistory",
                    Fields = fields
                });
                _pending.Remove(frame);
            }
            _confirmed = confirmed;
            _predicted = predicted;
        }

        internal static Dictionary<string, string> Capture(IWorld world, int frame)
        {
            if (world?.Services?.TryResolve<MobaActorRegistry>(out var actors) != true) return null;
            var result = new MobaCanonicalStateExporter(actors, world.Id.Value).Capture(new FrameIndex(frame)).Entries
                .ToDictionary(entry => $"Actor/{entry.EntityId}/Canonical/{entry.ComponentId}/{entry.FieldName}/{entry.ValueKind}", entry => entry.RawValue);
            foreach (var pair in actors.Entries)
                result.Add($"Actor/{pair.Key}/Identity/Version", actors.GetEntityVersion(pair.Key).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return result;
        }
    }
}
