#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace AbilityKit.BattleScenario.Editor
{
    /// <summary>
    /// 本地状态同步验收检查点的回放格式。仅供编辑器及同源测试使用，
    /// 不依赖状态同步实现，不执行场景命令，也不是快照传输协议。
    /// </summary>
    internal sealed class LocalStateSyncReplay
    {
        private const string FormatId = "abilitykit.local-statesync-replay";
        private const int CheckpointOnlyVersion = 1;
        private const int CurrentVersion = 2;
        internal const int SkillTrackVersion = 3;
        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Include,
            MissingMemberHandling = MissingMemberHandling.Error,
            TypeNameHandling = TypeNameHandling.None,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
            MaxDepth = 12,
        };

        [JsonProperty(Required = Required.Always)] internal string Format = FormatId;
        [JsonProperty(Required = Required.Always)] internal int Version = CurrentVersion;
        [JsonProperty(Required = Required.Always)] internal string CaseId = string.Empty;
        [JsonProperty(Required = Required.Always)] internal string Variant = string.Empty;
        [JsonProperty(Required = Required.Always)] internal int TickRate;
        /// <summary>
        /// 可选的绘图轴和刻度说明；不参与对账或位置推导。
        /// </summary>
        [JsonProperty("positionLabel", NullValueHandling = NullValueHandling.Ignore)] internal string? PositionLabel = null;
        [JsonProperty("actorModelId", NullValueHandling = NullValueHandling.Ignore)] internal int? ActorModelId = null;
        [JsonProperty("dualWorldPoseTrack", DefaultValueHandling = DefaultValueHandling.Ignore)] internal bool DualWorldPoseTrack;
        [JsonProperty("skillDelivery", NullValueHandling = NullValueHandling.Ignore)] internal SkillDeliveryObservation? SkillDelivery;
        [JsonProperty(Required = Required.Always)] internal Checkpoint[] Checkpoints = Array.Empty<Checkpoint>();

        internal bool HasStepPositions => Version == CurrentVersion;
        internal bool HasPresentationTrack => Checkpoints.Length > 0 && Checkpoints[0]?.Presentation != null;

        internal string Serialize()
        {
            Validate();
            return JsonConvert.SerializeObject(this, Settings);
        }

        internal static LocalStateSyncReplay Parse(string json)
        {
            var replay = JsonConvert.DeserializeObject<LocalStateSyncReplay>(json, Settings)
                         ?? throw new InvalidDataException("本地状态同步回放为空。");
            replay.Validate();
            return replay;
        }

        internal bool HasFormalRollbackStages => SkillDelivery is
            { FormalBattleCandidate: true, Fallback: null, Steps: { Length: > 0 } };

        /// <summary>
        /// 直接预览只播放已对外可见的状态；逐 Tick 检查另外展开未发布的恢复与重演样本。
        /// </summary>
        internal Timeline BuildPreviewTimeline(bool direct) =>
            BuildTimeline(inspectSteps: !direct, includeOldPrediction: HasFormalRollbackStages);

        internal Timeline BuildTimeline(bool inspectSteps = true, bool includeOldPrediction = false)
        {
            var frames = new List<Frame>(Checkpoints.Length);
            var deliveries = new DeliveryRange[Checkpoints.Length];
            var skillDeliveries = SkillDelivery?.GetAuthorityDeliveries() ?? Array.Empty<SkillAuthorityDelivery>();
            var nextSkillDelivery = 0;
            for (var deliveryIndex = 0; deliveryIndex < Checkpoints.Length; deliveryIndex++)
            {
                var point = Checkpoints[deliveryIndex];
                var firstFrame = frames.Count;
                var prior = deliveryIndex > 0 ? Checkpoints[deliveryIndex - 1] : null;
                if (prior?.Generation != point.Generation) prior = null;
                var previousPrediction = prior?.Prediction;
                SkillAuthorityDelivery? authorityDelivery = null;
                if (nextSkillDelivery < skillDeliveries.Length && skillDeliveries[nextSkillDelivery].DeliveryTick == point.DeliveryTick)
                {
                    var primary = nextSkillDelivery == 0;
                    authorityDelivery = skillDeliveries[nextSkillDelivery++];
                    var changed = !point.Skill!.OldPrediction.Matches(point.Skill.Published);
                    if (prior != null && (primary || changed) &&
                        (includeOldPrediction || !inspectSteps && (SkillDelivery!.FormalFlight ||
                            point.Skill.OldPrediction.Pose != null && prior.AuthorityPose != null)))
                        frames.Add(new Frame(point, deliveryIndex, FramePhase.BeforePublication, previousPose: prior.AuthorityPose,
                            previousFlight: prior.CommittedFlight, previousAppliedTick: prior.AppliedTick,
                            authorityDelivery: authorityDelivery));
                    if (inspectSteps && SkillDelivery!.Fallback == null)
                    {
                        var firstTick = Checkpoints[0].DeliveryTick;
                        var anchor = Checkpoints[authorityDelivery.AnchorTick - firstTick];
                        if (primary || changed)
                            frames.Add(new Frame(point, deliveryIndex, FramePhase.Compare, skillReference: anchor, authorityDelivery: authorityDelivery));
                        if (authorityDelivery.Steps.Length > 0)
                        {
                            frames.Add(new Frame(point, deliveryIndex, FramePhase.Anchor, skillReference: anchor, authorityDelivery: authorityDelivery));
                            foreach (var step in authorityDelivery.Steps)
                                frames.Add(new Frame(point, deliveryIndex, FramePhase.ReplayTick,
                                    skillReference: Checkpoints[step.Tick - firstTick], skillStep: step, authorityDelivery: authorityDelivery));
                        }
                    }
                }
                if (inspectSteps && point.Steps is { Length: > 0 } steps)
                {
                    var comparison = point.ComparisonTick.HasValue ? FindComparison(deliveryIndex, point) : prior;
                    if (comparison?.Prediction is int comparedPosition && point.Authority.HasValue)
                        frames.Add(new Frame(point, deliveryIndex, FramePhase.Compare, previousPrediction: comparedPosition,
                            previousPose: comparison.PredictionPose));
                    frames.Add(new Frame(point, deliveryIndex, FramePhase.Anchor, steps[0]));
                    foreach (var step in steps)
                        frames.Add(new Frame(point, deliveryIndex, FramePhase.ReplayTick, step, previousPrediction));
                }
                deliveries[deliveryIndex] = new DeliveryRange(firstFrame, frames.Count);
                frames.Add(new Frame(point, deliveryIndex, FramePhase.Checkpoint, previousPrediction: previousPrediction,
                    authorityDelivery: authorityDelivery));
            }
            return new Timeline(CaseId, frames, deliveries, skillDeliveries);
        }

        internal void Validate()
        {
            if (Format != FormatId || (Version != CheckpointOnlyVersion && Version != CurrentVersion && Version != SkillTrackVersion))
                throw new InvalidDataException("不支持的本地状态同步回放格式或版本。");
            if (string.IsNullOrWhiteSpace(CaseId) || string.IsNullOrWhiteSpace(Variant) || TickRate <= 0 || Checkpoints.Length == 0)
                throw new InvalidDataException("本地状态同步回放缺少用例、变体、Tick 频率或检查点。");
            if (ActorModelId.HasValue && (ActorModelId <= 0 ||
                (Version != CurrentVersion && SkillDelivery?.RecordsActorPosition != true)))
                throw new InvalidDataException("演员投影需要有效模型标识和逐 Tick 回放格式。");
            if ((Version == SkillTrackVersion) != (SkillDelivery != null))
                throw new InvalidDataException("技能轨道需要独立的交付观测和对应回放版本。");
            if (DualWorldPoseTrack && (Version != CurrentVersion || !ActorModelId.HasValue))
                throw new InvalidDataException("双世界姿态轨需要逐 Tick 录制与模型。");

            var previousTick = 0;
            for (var index = 0; index < Checkpoints.Length; index++)
            {
                var point = Checkpoints[index];
                if (point == null || string.IsNullOrWhiteSpace(point.Command) || point.DeliveryTick < previousTick)
                    throw new InvalidDataException("本地状态同步回放存在空检查点、无名命令或倒序检查点。");
                ValidateSteps(point);
                ValidatePresentation(point, index == 0 ? null : Checkpoints[index - 1]);
                if (point.CommittedFlight != null && (SkillDelivery?.FormalFlight != true || !point.CommittedFlight.IsValid))
                    throw new InvalidDataException("权威弹体样本仅属于正式飞行轨道。");
                if ((SkillDelivery != null) != (point.Skill != null))
                    throw new InvalidDataException("每个技能 Tick 必须包含独立的权威、旧预测和发布观测。");
                if (point.ComparisonTick.HasValue && (point.ComparisonTick != point.AppliedTick ||
                    point.Steps is not { Length: > 0 } || !point.Authority.HasValue || FindComparison(index, point) == null))
                    throw new InvalidDataException("同 Tick 对照缺少同代预测或权威样本。");
                if (SkillDelivery != null)
                {
                    if (point.AuthorityPose?.IsValid != (ActorModelId.HasValue ? true : (bool?)null))
                        throw new InvalidDataException("技能预览需要每个 Tick 的已提交权威姿态。");
                }
                else ValidatePose(point.AuthorityPose, point.Authority);
                if (DualWorldPoseTrack && point.AuthorityPose == null)
                    throw new InvalidDataException("双世界姿态轨不能缺少权威参考。");
                ValidatePose(point.PredictionPose, point.Prediction);
                if (point.Steps != null)
                    foreach (var step in point.Steps) ValidatePose(step.AfterPose, step.After);
                previousTick = point.DeliveryTick;
            }
            if (SkillDelivery is { } skill)
            {
                ValidateSkillDelivery(skill);
                ValidateAdditionalDeliveries(skill);
            }
        }

        private void ValidateSkillDelivery(SkillDeliveryObservation skill)
        {
            var firstTick = Checkpoints[0].DeliveryTick;
            var lastTick = Checkpoints[Checkpoints.Length - 1].DeliveryTick;
            var inputRangeValid = skill.TerminalOnly || (skill.FormalWindup && !skill.FormalMovement)
                ? skill.FormalBattleCandidate && skill.InputTick == 0 && skill.PendingSequence == 0 &&
                    !skill.ReplayedSequence.HasValue && skill.OldInputRejectCode == null
                : skill.InputTick > skill.AnchorTick && skill.DeliveryTick > skill.InputTick &&
                    skill.PendingSequence > skill.TerminalThroughSequence;
            var startsFromPreCast = skill.FormalSkillMotion && skill.TerminalThroughSequence == 0 &&
                skill.InputTick == skill.FirstInputTick && skill.AnchorTick < skill.FirstInputTick;
            if (!inputRangeValid || skill.FirstInputTick < firstTick || skill.AnchorTick < firstTick ||
                (skill.AnchorTick <= skill.FirstInputTick && !startsFromPreCast) ||
                skill.DeliveryTick <= skill.AnchorTick || skill.DeliveryTick > lastTick || skill.TerminalThroughSequence < 0 ||
                string.IsNullOrWhiteSpace(skill.PrimaryLabel) ||
                string.IsNullOrWhiteSpace(skill.SecondaryLabel) || (skill.CastEconomy && skill.CastProgressOnly) ||
                (skill.FormalBattleCandidate && (!skill.CastEconomy || skill.Fallback != null)) ||
                (skill.FormalMovement && !skill.FormalBattleCandidate) ||
                (skill.FormalSkillMotion && (!skill.FormalBattleCandidate || skill.FormalFlight || skill.FormalMovement ||
                    skill.FormalWindup || !ActorModelId.HasValue)) ||
                (skill.PreviewCastSkillId.HasValue && (skill.PreviewCastSkillId <= 0 || !skill.FormalBattleCandidate || !ActorModelId.HasValue)) ||
                (skill.PreviewCastingPath != null && (!skill.PreviewCastSkillId.HasValue || skill.PreviewCastingPath.Length > 128 ||
                    !skill.PreviewCastingPath.StartsWith("life/alive/action/casting.", StringComparison.Ordinal))) ||
                (skill.PreviewFlightTemplateId.HasValue && (skill.PreviewFlightTemplateId <= 0 || !skill.FormalFlight || !ActorModelId.HasValue)) ||
                (skill.FormalFlight && (!skill.FormalBattleCandidate || skill.FormalMovement || skill.FormalWindup)))
                throw new InvalidDataException("技能交付的输入序号、名称或 Tick 范围无效。");

            var recordsPosition = skill.RecordsActorPosition && (!skill.FormalFlight || ActorModelId.HasValue);
            for (var index = 0; index < Checkpoints.Length; index++)
            {
                var point = Checkpoints[index];
                var sample = point.Skill!;
                if ((long)point.DeliveryTick != (long)firstTick + index || point.Authority.HasValue || point.Prediction.HasValue ||
                    point.ReplayTicks.Length != 0 || point.Commit != null || point.PublishedPosition.HasValue ||
                    !sample.Authority.IsValid || !sample.OldPrediction.IsValid || !sample.Published.IsValid ||
                    sample.Authority.PositionX.HasValue != recordsPosition ||
                    sample.OldPrediction.PositionX.HasValue != recordsPosition ||
                    sample.Published.PositionX.HasValue != recordsPosition ||
                    !HasExpectedSkillPose(sample.Authority) || !HasExpectedSkillPose(sample.OldPrediction) ||
                    !HasExpectedSkillPose(sample.Published) ||
                    (!skill.FormalFlight && (sample.Authority.Flight != null || sample.OldPrediction.Flight != null ||
                        sample.Published.Flight != null)) ||
                    (point.DeliveryTick < skill.DeliveryTick && !sample.OldPrediction.Matches(sample.Published)))
                    throw new InvalidDataException("技能 Tick 不连续、混入位置轨道，或在交付前发布了候选状态。");
            }

            var anchorPoint = Checkpoints[skill.AnchorTick - firstTick];
            var deliveryPoint = Checkpoints[skill.DeliveryTick - firstTick];
            var anchor = anchorPoint.Skill!;
            var delivery = deliveryPoint.Skill!;
            if (skill.Fallback is { } fallback)
            {
                ValidateSkillFallback(skill, fallback, anchorPoint, deliveryPoint);
                return;
            }

            if (skill.TerminalThroughSequence == 0 && !startsFromPreCast)
                throw new InvalidDataException("技能和解需要已终结的输入前缀。");
            var matches = anchor.Authority.Matches(anchor.OldPrediction);
            if (skill.FormalWindup && (!anchor.Authority.CastElapsedMs.HasValue || !anchor.OldPrediction.CastElapsedMs.HasValue))
                throw new InvalidDataException("正式前摇回放缺少同 Tick 的前摇进度对照。");
            if (matches && !skill.FormalBattleCandidate)
            {
                if (skill.Steps.Length != 0 || skill.ReplayedSequence.HasValue || !delivery.OldPrediction.Matches(delivery.Published))
                    throw new InvalidDataException("确认分支必须保留原预测，不应包含重演。");
                return;
            }

            if (skill.Steps.Length != skill.DeliveryTick - skill.AnchorTick ||
                (!skill.TerminalOnly && skill.ReplayedSequence != skill.PendingSequence))
                throw new InvalidDataException("技能重演必须覆盖锚点后的所有 Tick 和仍待终结的输入。");
            for (var index = 0; index < skill.Steps.Length; index++)
            {
                var step = skill.Steps[index];
                if (step == null || step.Tick != skill.AnchorTick + index + 1 || !step.State.IsValid ||
                    step.State.PositionX.HasValue != recordsPosition || !HasExpectedSkillPose(step.State) ||
                    (!skill.FormalFlight && step.State.Flight != null) ||
                    (step.InputSequence.HasValue && (step.Tick != skill.InputTick || step.InputSequence != skill.ReplayedSequence)) ||
                    (step.InputRejection != null &&
                        (!skill.CastEconomy || step.Tick != skill.InputTick || string.IsNullOrWhiteSpace(step.InputRejection))))
                    throw new InvalidDataException("技能重演缺少连续的候选观测。");
            }
            if (!skill.Steps[skill.Steps.Length - 1].State.Matches(delivery.Published))
                throw new InvalidDataException("技能重演后的发布结果与最后一个候选状态不一致。");
            if (skill.FormalBattleCandidate && deliveryPoint.AppliedTick != skill.AnchorTick)
                throw new InvalidDataException("正式战斗候选的追平不得推进已提交的权威 Tick。");
        }

        /// <summary>
        /// 校验后续权威交付的数据边界，不规定特定技能、终结数量或表现结果。
        /// </summary>
        private void ValidateAdditionalDeliveries(SkillDeliveryObservation skill)
        {
            if (skill.LegacyFinalConfirmation != null && skill.AdditionalDeliveries != null)
                throw new InvalidDataException("回放不能混用两种后续交付格式。");
            var deliveries = skill.GetAuthorityDeliveries();
            if (deliveries.Length < 2) return;
            var firstTick = Checkpoints[0].DeliveryTick;
            var lastTick = Checkpoints[Checkpoints.Length - 1].DeliveryTick;
            if (!skill.FormalBattleCandidate || skill.Fallback != null)
                throw new InvalidDataException("后续交付需要可观测的正式候选轨道。");
            for (var ordinal = 1; ordinal < deliveries.Length; ordinal++)
            {
                var previous = deliveries[ordinal - 1];
                var delivery = deliveries[ordinal];
                if (delivery == null || delivery.DeliveryTick <= previous.DeliveryTick || delivery.DeliveryTick > lastTick ||
                    delivery.AnchorTick < previous.AnchorTick || delivery.AnchorTick > delivery.DeliveryTick ||
                    delivery.TerminalThroughSequence < previous.TerminalThroughSequence || delivery.PendingCount < 0 ||
                    delivery.Steps == null || delivery.Steps.Length != delivery.DeliveryTick - delivery.AnchorTick)
                    throw new InvalidDataException("后续权威交付的顺序、范围或终结观测无效。");
                var published = Checkpoints[delivery.DeliveryTick - firstTick];
                if (published.AppliedTick != delivery.AnchorTick ||
                    published.Generation != Checkpoints[delivery.AnchorTick - firstTick].Generation ||
                    published.Generation != Checkpoints[previous.DeliveryTick - firstTick].Generation)
                    throw new InvalidDataException("后续权威交付与已提交 Tick 或会话代际不符。");
                for (var tick = previous.DeliveryTick; tick < delivery.DeliveryTick; tick++)
                    if (Checkpoints[tick - firstTick].AppliedTick != previous.AnchorTick ||
                        Checkpoints[tick - firstTick].Generation != published.Generation)
                        throw new InvalidDataException("两次交付之间的权威轨推进到了未记录的提交。");
                long lastInput = delivery.TerminalThroughSequence;
                for (var index = 0; index < delivery.Steps.Length; index++)
                {
                    var step = delivery.Steps[index];
                    if (step == null || step.Tick != delivery.AnchorTick + index + 1 || step.State?.IsValid != true ||
                        step.State.PositionX.HasValue != published.Skill!.Published.PositionX.HasValue ||
                        !HasExpectedSkillPose(step.State) || (!skill.FormalFlight && step.State.Flight != null) ||
                        (step.InputSequence.HasValue && step.InputSequence.Value <= lastInput) ||
                        (step.InputRejection != null && (!step.InputSequence.HasValue || string.IsNullOrWhiteSpace(step.InputRejection))))
                        throw new InvalidDataException("后续权威交付缺少连续的候选观测或重演了已终结输入。");
                    lastInput = step.InputSequence ?? lastInput;
                }
                var result = delivery.Steps.Length == 0 ? published.Skill!.Authority : delivery.Steps[delivery.Steps.Length - 1].State;
                if (!result.Matches(published.Skill!.Published))
                    throw new InvalidDataException("后续交付的最终候选与发布观测不一致。");
            }
            var lastDelivery = deliveries[deliveries.Length - 1];
            var lastGeneration = Checkpoints[lastDelivery.DeliveryTick - firstTick].Generation;
            for (var index = lastDelivery.DeliveryTick - firstTick + 1; index < Checkpoints.Length; index++)
                if (Checkpoints[index].AppliedTick != lastDelivery.AnchorTick || Checkpoints[index].Generation != lastGeneration)
                    throw new InvalidDataException("最后一次交付之后出现了未记录的权威提交。");
        }

        private bool HasExpectedSkillPose(SkillState state) => state.Pose is { } pose
            ? ActorModelId.HasValue && pose.IsValid && pose.X == state.PositionX && pose.Y == state.PositionY && pose.Z == state.PositionZ
            : !ActorModelId.HasValue;

        private static void ValidateSkillFallback(SkillDeliveryObservation skill, SkillFallbackObservation fallback,
            Checkpoint anchor, Checkpoint delivery)
        {
            var changedGeneration = fallback.Reason == SkillReplayCase.GenerationChanged;
            var adopted = changedGeneration ? delivery : anchor;
            var validReason = fallback.Reason switch
            {
                SkillReplayCase.HistoryGap => skill.TerminalThroughSequence > 0 && fallback.RetainedInputCount > 0 &&
                    fallback.MissingHistoryTick > skill.AnchorTick && fallback.MissingHistoryTick <= skill.DeliveryTick,
                SkillReplayCase.MissingProof => skill.TerminalThroughSequence == 0 && fallback.RetainedInputCount > 0 &&
                    !fallback.MissingHistoryTick.HasValue,
                SkillReplayCase.GenerationChanged => skill.TerminalThroughSequence == 0 && fallback.RetainedInputCount == 0 &&
                    !fallback.MissingHistoryTick.HasValue,
                _ => false,
            };
            if (!validReason || !skill.CastProgressOnly || skill.Steps.Length != 0 || skill.ReplayedSequence.HasValue ||
                (changedGeneration ? delivery.Generation <= anchor.Generation : delivery.Generation != anchor.Generation) ||
                delivery.AppliedTick != adopted.DeliveryTick || !adopted.Skill!.Authority.Matches(delivery.Skill!.Published))
                throw new InvalidDataException("技能降级必须采用有效的权威截面，不得发布重演候选或混用旧代历史。");
        }

        private void ValidatePresentation(Checkpoint point, Checkpoint? prior)
        {
            var sample = point.Presentation;
            if (HasPresentationTrack != (sample != null))
                throw new InvalidDataException("表现轨道需要为每个 Tick 提供独立观测。");
            if (sample == null) return;
            if (Version != CurrentVersion || ActorModelId.HasValue || point.ReplayTicks.Length != 0 ||
                (prior != null && (long)point.DeliveryTick != (long)prior.DeliveryTick + 1) ||
                string.IsNullOrWhiteSpace(sample.Phase) || string.IsNullOrWhiteSpace(sample.CueCommand) ||
                string.IsNullOrWhiteSpace(sample.RejectReason) ||
                sample.Active < 0 || sample.Active > 1 || sample.Created < 0 || sample.Destroyed < 0 ||
                sample.Created - sample.Destroyed != sample.Active ||
                (sample.Active == 1) != (sample.View != null) || (sample.Active == 1) != (sample.Handle is > 0) ||
                (sample.Active == 0 && sample.Handle.HasValue))
                throw new InvalidDataException("表现轨道的 Tick、位置或实例计数无效。");
        }

        private Checkpoint? FindComparison(int index, Checkpoint point)
        {
            for (var prior = index - 1; prior >= 0; prior--)
            {
                var sample = Checkpoints[prior];
                if (sample.Generation != point.Generation || sample.DeliveryTick < point.ComparisonTick) break;
                if (sample.DeliveryTick == point.ComparisonTick && sample.Prediction.HasValue) return sample;
            }
            return null;
        }

        private void ValidatePose(ActorPose? pose, int? plottedPosition)
        {
            if (pose == null) return;
            if (!ActorModelId.HasValue || !plottedPosition.HasValue || !pose.IsValid ||
                Math.Round(pose.Z * 1000f) != plottedPosition.Value)
                throw new InvalidDataException("演员姿态无效或与录制的 Z 轴观测不一致。");
        }

        /// <summary>
        /// 实际观测的世界空间位置与四元数；缺失时不合成姿态。
        /// </summary>
        internal sealed class ActorPose
        {
            [JsonProperty(Required = Required.Always)] internal float X { get; set; }
            [JsonProperty(Required = Required.Always)] internal float Y { get; set; }
            [JsonProperty(Required = Required.Always)] internal float Z { get; set; }
            [JsonProperty(Required = Required.Always)] internal float Qx { get; set; }
            [JsonProperty(Required = Required.Always)] internal float Qy { get; set; }
            [JsonProperty(Required = Required.Always)] internal float Qz { get; set; }
            [JsonProperty(Required = Required.Always)] internal float Qw { get; set; }

            internal bool IsValid => Finite(X) && Finite(Y) && Finite(Z) &&
                Math.Abs(Qx * Qx + Qy * Qy + Qz * Qz + Qw * Qw - 1f) < 0.01f;

            private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

            internal bool Matches(ActorPose other) => X == other.X && Y == other.Y && Z == other.Z &&
                Qx == other.Qx && Qy == other.Qy && Qz == other.Qz && Qw == other.Qw;
        }

        private void ValidateSteps(Checkpoint point)
        {
            if (Version != CurrentVersion)
            {
                if (point.Steps != null)
                    throw new InvalidDataException("此回放版本不包含逐 Tick 重演位置。");
                return;
            }

            var steps = point.Steps;
            if (steps == null || steps.Length != point.ReplayTicks.Length)
                throw new InvalidDataException("逐 Tick 重演位置与已观测的重演 Tick 数量不一致。");

            var previousTick = -1;
            var previousPosition = point.Authority;
            for (var index = 0; index < steps.Length; index++)
            {
                var step = steps[index];
                if (step == null || step.Tick != point.ReplayTicks[index] || step.Tick <= previousTick ||
                    step.Tick > point.DeliveryTick || (previousPosition.HasValue && previousPosition.Value != step.Before))
                    throw new InvalidDataException("逐 Tick 重演的时间或位置不连续。");
                previousTick = step.Tick;
                previousPosition = step.After;
            }
            if (steps.Length > 0 && point.Prediction.HasValue && point.Prediction != previousPosition)
                throw new InvalidDataException("最后的重演位置与检查点的预测位置不一致。");
        }

        /// <summary>
        /// 一次交付或场景动作后的观测值。只有实际观测值；空值不推导为零或上一帧。
        /// </summary>
        internal sealed class Checkpoint
        {
            [JsonProperty(Required = Required.Always)] internal string Command = string.Empty;
            [JsonProperty(Required = Required.Always)] internal int DeliveryTick;
            [JsonProperty(Required = Required.Always)] internal int Generation;
            [JsonProperty(Required = Required.AllowNull)] internal string? Admission;
            [JsonProperty(Required = Required.AllowNull)] internal string? Validation;
            [JsonProperty(Required = Required.AllowNull)] internal string? Reconciliation;
            [JsonProperty(Required = Required.Always)] internal long Sequence;
            [JsonProperty(Required = Required.Always)] internal int AppliedTick;
            [JsonProperty(Required = Required.Always)] internal int BaselineTick;
            [JsonProperty(Required = Required.AllowNull)] internal long? PublishedRevision;
            [JsonProperty(Required = Required.Always)] internal long ReconciledRevision;
            [JsonProperty(Required = Required.Always)] internal long TerminalSequence;
            [JsonProperty(Required = Required.Always)] internal bool StreamWaiting;
            [JsonProperty(Required = Required.Always)] internal bool PredictionWaiting;
            [JsonProperty(Required = Required.Always)] internal int Imports;
            [JsonProperty(Required = Required.AllowNull)] internal int? PublishedPosition;
            [JsonProperty(Required = Required.AllowNull)] internal int? Authority;
            [JsonProperty(Required = Required.AllowNull)] internal int? Prediction;
            /// <summary>
            /// 明确指定用于对照的同代预测观测 Tick；旧录制仍显示交付前最后一次观测。
            /// </summary>
            [JsonProperty("comparisonTick", NullValueHandling = NullValueHandling.Ignore)] internal int? ComparisonTick = null;
            [JsonProperty("authorityPose", NullValueHandling = NullValueHandling.Ignore)] internal ActorPose? AuthorityPose = null;
            [JsonProperty("predictionPose", NullValueHandling = NullValueHandling.Ignore)] internal ActorPose? PredictionPose = null;
            [JsonProperty(Required = Required.Always)] internal long[] Pending = Array.Empty<long>();
            [JsonProperty(Required = Required.Always)] internal int[] ReplayTicks = Array.Empty<int>();
            [JsonProperty("replaySteps", NullValueHandling = NullValueHandling.Ignore)] internal ReplayStep[]? Steps;
            [JsonProperty("commit", NullValueHandling = NullValueHandling.Ignore)] internal CommitObservation? Commit;
            [JsonProperty("presentation", NullValueHandling = NullValueHandling.Ignore)] internal PresentationObservation? Presentation;
            [JsonProperty("skill", NullValueHandling = NullValueHandling.Ignore)] internal SkillTickObservation? Skill;
            [JsonProperty("committedFlight", NullValueHandling = NullValueHandling.Ignore)] internal FlightSample? CommittedFlight;

            /// <summary>
            /// 独立权威世界有位置观测，但该检查点尚未提交快照。
            /// </summary>
            internal bool HasUndeliveredAuthorityReference => Authority.HasValue && AppliedTick < 0 && !PublishedRevision.HasValue;
        }

        /// <summary>
        /// 离线技能样例的一次权威交付及原样保留的候选步进；不参与正式会话。
        /// </summary>
        internal sealed class SkillDeliveryObservation
        {
            [JsonProperty(Required = Required.Always)] internal string PrimaryLabel = string.Empty;
            [JsonProperty(Required = Required.Always)] internal string SecondaryLabel = string.Empty;
            [JsonProperty(Required = Required.Always)] internal int FirstInputTick;
            [JsonProperty(Required = Required.Always)] internal int AnchorTick;
            [JsonProperty(Required = Required.Always)] internal int InputTick;
            [JsonProperty(Required = Required.Always)] internal int DeliveryTick;
            [JsonProperty(Required = Required.Always)] internal long TerminalThroughSequence;
            [JsonProperty(Required = Required.Always)] internal long PendingSequence;
            [JsonProperty(Required = Required.AllowNull)] internal long? ReplayedSequence;
            [JsonProperty(Required = Required.AllowNull)] internal string? OldInputRejectCode;
            [JsonProperty("castProgressOnly", DefaultValueHandling = DefaultValueHandling.Ignore)] internal bool CastProgressOnly;
            [JsonProperty("castEconomy", DefaultValueHandling = DefaultValueHandling.Ignore)] internal bool CastEconomy;
            [JsonProperty("formalBattleCandidate", DefaultValueHandling = DefaultValueHandling.Ignore)] internal bool FormalBattleCandidate;
            [JsonProperty("formalWindup", DefaultValueHandling = DefaultValueHandling.Ignore)] internal bool FormalWindup;
            [JsonProperty("formalMovement", DefaultValueHandling = DefaultValueHandling.Ignore)] internal bool FormalMovement;
            [JsonProperty("formalSkillMotion", DefaultValueHandling = DefaultValueHandling.Ignore)] internal bool FormalSkillMotion;
            [JsonProperty("formalFlight", DefaultValueHandling = DefaultValueHandling.Ignore)] internal bool FormalFlight;
            internal bool TerminalOnly => FormalBattleCandidate && !FormalMovement && PendingSequence == 0;
            internal bool RecordsActorPosition => FormalMovement || FormalSkillMotion || FormalFlight ||
                (TerminalOnly && PreviewCastSkillId.HasValue);
            [JsonProperty("pendingInputLabel", NullValueHandling = NullValueHandling.Ignore)] internal string? PendingInputLabel;
            internal string PendingInputDisplay => PendingInputLabel ?? (FormalMovement ? "移动转向" : SecondaryLabel);
            [JsonProperty("previewCastSkillId", NullValueHandling = NullValueHandling.Ignore)] internal int? PreviewCastSkillId;
            [JsonProperty("previewCastingPath", NullValueHandling = NullValueHandling.Ignore)] internal string? PreviewCastingPath;
            [JsonProperty("previewFlightTemplateId", NullValueHandling = NullValueHandling.Ignore)] internal int? PreviewFlightTemplateId;
            [JsonProperty("fallback", NullValueHandling = NullValueHandling.Ignore)] internal SkillFallbackObservation? Fallback;
            [JsonProperty("finalConfirmation", NullValueHandling = NullValueHandling.Ignore)] internal SkillAuthorityDelivery? LegacyFinalConfirmation;
            [JsonProperty("additionalDeliveries", NullValueHandling = NullValueHandling.Ignore)] internal SkillAuthorityDelivery[]? AdditionalDeliveries;
            [JsonProperty(Required = Required.Always)] internal SkillReplayStep[] Steps = Array.Empty<SkillReplayStep>();

            /// <summary>
            /// 将既有首交付字段和旧版收招记录映射到同一条交付时间线。
            /// </summary>
            internal SkillAuthorityDelivery[] GetAuthorityDeliveries()
            {
                var additional = AdditionalDeliveries ?? (LegacyFinalConfirmation is { } legacy
                    ? new[] { legacy } : Array.Empty<SkillAuthorityDelivery>());
                var deliveries = new SkillAuthorityDelivery[additional.Length + 1];
                deliveries[0] = new SkillAuthorityDelivery
                {
                    AnchorTick = AnchorTick, DeliveryTick = DeliveryTick, TerminalThroughSequence = TerminalThroughSequence,
                    PendingCount = Fallback?.RetainedInputCount ?? (PendingSequence > 0 ? 1 : 0), Steps = Steps,
                };
                Array.Copy(additional, 0, deliveries, 1, additional.Length);
                return deliveries;
            }
        }

        /// <summary>
        /// 本地一次权威交付的边界和实际候选步进；交付前后状态引用同 Tick 检查点。
        /// </summary>
        internal sealed class SkillAuthorityDelivery
        {
            [JsonProperty(Required = Required.Always)] internal int AnchorTick;
            [JsonProperty(Required = Required.Always)] internal int DeliveryTick;
            [JsonProperty(Required = Required.Always)] internal long TerminalThroughSequence;
            [JsonProperty(Required = Required.Always)] internal int PendingCount;
            [JsonProperty(Required = Required.Always)] internal SkillReplayStep[] Steps = Array.Empty<SkillReplayStep>();
        }

        /// <summary>
        /// 离线施法配方的选择项，不定义任何线上协议语义。
        /// </summary>
        internal enum SkillReplayCase
        {
            Confirmed, Rejected, HistoryGap, MissingProof, GenerationChanged, EconomyConfirmed, EconomyRejected,
            BattleCastConfirmed, BattleCastRejected,
            /// <summary>
            /// 仅供自动化验证在途施法逻辑恢复，不作为预览配方；保留枚举值兼容既有录像。
            /// </summary>
            BattleCastWindup,
            BattleCastMoveWindup, BattleCastMoveRejectBeforeRelease,
            BattleFlightRestore, BattleFlightReplay, BattleFlightReject,
            BattleCastRetryWindup, BattleFlightMatch, BattleFlightRestoreAfterExpiry,
            BattleSkillMotionMatch, BattleSkillMotionReject, BattleCastDeniedByOpponent,
            RemoteDirectionMatch, RemoteDirectionReverse,
            RosterReplacement, RosterReplacementMissingProof, FixedRosterFlight,
            FirstHitMatch, FirstHitCorrection,
        }

        /// <summary>
        /// 降级时不发布候选，仅记录原因、保留的待确认输入数量和缺失的封存 Tick。
        /// </summary>
        internal sealed class SkillFallbackObservation
        {
            [JsonProperty(Required = Required.Always)]
            [JsonConverter(typeof(Newtonsoft.Json.Converters.StringEnumConverter))]
            internal SkillReplayCase Reason;
            [JsonProperty(Required = Required.Always)] internal int RetainedInputCount;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] internal int? MissingHistoryTick;
        }

        /// <summary>
        /// 同一 Tick 的三条技能观测轨道，不插值、不推导缺失结果。
        /// </summary>
        internal sealed class SkillTickObservation
        {
            [JsonProperty(Required = Required.Always)] internal SkillState Authority = null!;
            [JsonProperty(Required = Required.Always)] internal SkillState OldPrediction = null!;
            [JsonProperty(Required = Required.Always)] internal SkillState Published = null!;
        }

        /// <summary>
        /// 追平期间单步执行产生的候选状态，尚未发布。
        /// </summary>
        internal sealed class SkillReplayStep
        {
            [JsonProperty("inputSequence", NullValueHandling = NullValueHandling.Ignore)] internal long? InputSequence;
            [JsonProperty(Required = Required.Always)] internal int Tick;
            [JsonProperty(Required = Required.Always)] internal SkillState State = null!;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] internal string? InputRejection;
        }

        /// <summary>
        /// 魔力、目标生命值以定点原值比较；冷却记录世界时钟的毫秒结束时刻。
        /// </summary>
        internal sealed class SkillState
        {
            [JsonProperty(Required = Required.Always)] internal long ManaRaw;
            [JsonProperty(Required = Required.Always)] internal long TargetHealthRaw;
            [JsonProperty(Required = Required.Always)] internal long PrimaryCooldownEndMs;
            [JsonProperty(Required = Required.Always)] internal long SecondaryCooldownEndMs;
            [JsonProperty("castElapsedMs", NullValueHandling = NullValueHandling.Ignore)] internal int? CastElapsedMs;
            [JsonProperty("positionX", NullValueHandling = NullValueHandling.Ignore)] internal float? PositionX;
            [JsonProperty("positionY", NullValueHandling = NullValueHandling.Ignore)] internal float? PositionY;
            [JsonProperty("positionZ", NullValueHandling = NullValueHandling.Ignore)] internal float? PositionZ;
            [JsonProperty("pose", NullValueHandling = NullValueHandling.Ignore)] internal ActorPose? Pose;
            [JsonProperty("flight", NullValueHandling = NullValueHandling.Ignore)] internal FlightSample? Flight;

            internal bool IsValid => ManaRaw >= 0 && TargetHealthRaw >= 0 && PrimaryCooldownEndMs >= 0 &&
                SecondaryCooldownEndMs >= 0 && (!CastElapsedMs.HasValue || CastElapsedMs >= 0) &&
                (PositionX.HasValue == PositionY.HasValue && PositionX.HasValue == PositionZ.HasValue) &&
                (!PositionX.HasValue || (Finite(PositionX.Value) && Finite(PositionY!.Value) && Finite(PositionZ!.Value))) &&
                (Flight == null || Flight.IsValid);

            private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

            internal bool Matches(SkillState other) => ManaRaw == other.ManaRaw && TargetHealthRaw == other.TargetHealthRaw &&
                PrimaryCooldownEndMs == other.PrimaryCooldownEndMs && SecondaryCooldownEndMs == other.SecondaryCooldownEndMs &&
                CastElapsedMs == other.CastElapsedMs && PositionX == other.PositionX &&
                PositionY == other.PositionY && PositionZ == other.PositionZ &&
                (Pose == null ? other.Pose == null : other.Pose != null && Pose.Matches(other.Pose)) &&
                (Flight == null ? other.Flight == null : Flight.Matches(other.Flight));
        }

        /// <summary>
        /// 已提交或已发布的逻辑弹体观测；位置以千分之一世界单位记录，不是表现句柄。
        /// </summary>
        internal sealed class FlightSample
        {
            [JsonProperty(Required = Required.Always)] internal int ProjectileId, ActorId, EntityVersion, LifeLeft, X, Y, Z;
            [JsonProperty(Required = Required.Always)] internal long DistanceLeftRaw;
            [JsonProperty("previewYawMilliradians", NullValueHandling = NullValueHandling.Ignore)] internal int? PreviewYawMilliradians;
            [JsonProperty("previewAgeTicks", NullValueHandling = NullValueHandling.Ignore)] internal int? PreviewAgeTicks;
            internal bool IsValid => ProjectileId > 0 && ActorId > 0 && EntityVersion > 0 && LifeLeft >= 0 && DistanceLeftRaw > 0 &&
                PreviewYawMilliradians.HasValue == PreviewAgeTicks.HasValue &&
                (!PreviewYawMilliradians.HasValue || PreviewYawMilliradians is >= -3142 and <= 3142 && PreviewAgeTicks >= 0);

            internal bool Matches(FlightSample? other) => other != null && ProjectileId == other.ProjectileId &&
                ActorId == other.ActorId && EntityVersion == other.EntityVersion && LifeLeft == other.LifeLeft &&
                X == other.X && Y == other.Y && Z == other.Z && DistanceLeftRaw == other.DistanceLeftRaw;
        }

        /// <summary>
        /// 单一表现对象的离线观测。实例句柄属于表现注册表，不是逻辑实体 ID；空位置表示本 Tick 没有观测。
        /// </summary>
        internal sealed class PresentationObservation
        {
            [JsonProperty(Required = Required.Always)] internal string Phase = string.Empty;
            [JsonProperty(Required = Required.Always)] internal string CueCommand = string.Empty;
            [JsonProperty(Required = Required.Always)] internal string RejectReason = string.Empty;
            [JsonProperty(Required = Required.Always)] internal bool Promoted;
            [JsonProperty(Required = Required.Always)] internal bool DuplicateIgnored;
            [JsonProperty(Required = Required.AllowNull)] internal PresentationPoint? Authority;
            [JsonProperty(Required = Required.AllowNull)] internal PresentationPoint? View;
            [JsonProperty(Required = Required.AllowNull)] internal int? Handle;
            [JsonProperty(Required = Required.Always)] internal int Active;
            [JsonProperty(Required = Required.Always)] internal long Created;
            [JsonProperty(Required = Required.Always)] internal long Destroyed;
        }

        /// <summary>
        /// 世界坐标的离线绘图采样，单位为千分之一世界单位。
        /// </summary>
        internal sealed class PresentationPoint
        {
            [JsonProperty(Required = Required.Always)] internal int X;
            [JsonProperty(Required = Required.Always)] internal int Y;
            [JsonProperty(Required = Required.Always)] internal int Z;
        }

        /// <summary>
        /// 提交夹具的独立观测：准入修订、当前物化值和本次尝试阶段，不以快照流字段代替。
        /// </summary>
        internal sealed class CommitObservation
        {
            [JsonProperty(Required = Required.AllowNull)] internal long? AdmittedRevision;
            [JsonProperty(Required = Required.AllowNull)] internal int? AdmittedTick;
            [JsonProperty(Required = Required.AllowNull)] internal long? MaterializedRevision;
            [JsonProperty(Required = Required.AllowNull)] internal int? MaterializedPosition;
            [JsonProperty(Required = Required.Always)] internal string[] Stages = Array.Empty<string>();
        }

        /// <summary>
        /// 实际步进回调入口与出口的候选位置，不代表独立对外发布的预测结果。
        /// </summary>
        internal sealed class ReplayStep
        {
            [JsonProperty(Required = Required.Always)] internal int Tick;
            [JsonProperty(Required = Required.Always)] internal int Before;
            [JsonProperty(Required = Required.Always)] internal int After;
            [JsonProperty("afterPose", NullValueHandling = NullValueHandling.Ignore)] internal ActorPose? AfterPose = null;
        }

        /// <summary>
        /// 同一次交付内依次对照旧预测、显示重演起点和实际步进，最后显示交付后的检查点。
        /// </summary>
        internal enum FramePhase { Compare, Anchor, ReplayTick, Checkpoint, BeforePublication }

        /// <summary>
        /// 时间线游标指向的实际观测；不插值、不为旧版文件合成重演位置。
        /// </summary>
        internal readonly struct Frame
        {
            internal readonly Checkpoint Point;
            internal readonly int DeliveryIndex;
            internal readonly FramePhase Phase;
            internal readonly ReplayStep? Step;
            internal readonly int? PreviousPrediction;
            internal readonly ActorPose? PredictionPose;
            private readonly ActorPose? _previewAuthorityPose;
            internal readonly Checkpoint? SkillReference;
            internal readonly SkillReplayStep? SkillStep;
            internal readonly SkillAuthorityDelivery? AuthorityDelivery;
            internal readonly FlightSample? FlightAuthority;
            internal readonly FlightSample? FlightPrediction;
            internal readonly int AuthorityProjectionTick;

            internal int PredictionProjectionTick => Phase switch
            {
                FramePhase.Anchor => AuthorityProjectionTick,
                FramePhase.Compare or FramePhase.ReplayTick => SkillReference?.DeliveryTick ?? Point.DeliveryTick,
                _ => Point.DeliveryTick,
            };

            internal int? PredictionCastElapsedMs => Phase switch
            {
                FramePhase.BeforePublication => Point.Skill?.OldPrediction.CastElapsedMs,
                FramePhase.Compare => SkillReference?.Skill?.OldPrediction.CastElapsedMs,
                FramePhase.Anchor => SkillReference?.Skill?.Authority.CastElapsedMs,
                FramePhase.ReplayTick => SkillStep?.State.CastElapsedMs,
                _ => Point.Skill?.Published.CastElapsedMs,
            };

            internal Frame(Checkpoint point, int deliveryIndex, FramePhase phase, ReplayStep? step = null,
                int? previousPrediction = null, ActorPose? previousPose = null,
                Checkpoint? skillReference = null, SkillReplayStep? skillStep = null, FlightSample? previousFlight = null,
                int? previousAppliedTick = null, SkillAuthorityDelivery? authorityDelivery = null)
            {
                Point = point;
                DeliveryIndex = deliveryIndex;
                Phase = phase;
                Step = step;
                PreviousPrediction = previousPrediction;
                SkillReference = skillReference;
                SkillStep = skillStep;
                AuthorityDelivery = authorityDelivery;
                AuthorityProjectionTick = previousAppliedTick ?? point.AppliedTick;
                FlightAuthority = phase == FramePhase.BeforePublication ? previousFlight : point.CommittedFlight;
                FlightPrediction = phase switch
                {
                    FramePhase.BeforePublication => point.Skill?.OldPrediction.Flight,
                    FramePhase.Compare => skillReference?.Skill?.OldPrediction.Flight,
                    FramePhase.Anchor => point.CommittedFlight,
                    FramePhase.ReplayTick => skillStep?.State.Flight,
                    _ => point.Skill?.Published.Flight,
                };
                _previewAuthorityPose = phase == FramePhase.BeforePublication ? previousPose : point.AuthorityPose;
                PredictionPose = phase switch
                {
                    FramePhase.BeforePublication => point.Skill?.OldPrediction.Pose,
                    FramePhase.Compare => skillReference?.Skill?.OldPrediction.Pose ?? previousPose,
                    FramePhase.Anchor => point.AuthorityPose,
                    FramePhase.ReplayTick => skillStep?.State.Pose ?? step?.AfterPose,
                    _ => point.Skill?.Published.Pose ?? point.PredictionPose,
                };
            }

            internal int? Position => Phase == FramePhase.Anchor ? Step?.Before : Step?.After;

            /// <summary>
            /// 回退起点直接复用权威姿态；该帧只绘制原色候选，避免完全重合的模型互相遮挡。
            /// </summary>
            internal bool SharesAnchorPose => Phase == FramePhase.Anchor && PredictionPose != null;

            internal ActorPose? RecordedAuthorityPose => _previewAuthorityPose;

            internal ActorPose? AuthorityProjectionPose => SharesAnchorPose ? null : RecordedAuthorityPose;
        }

        /// <summary>
        /// 一次交付在回放中的起点和最终检查点；没有重演时二者指向同一帧。
        /// </summary>
        internal readonly struct DeliveryRange
        {
            internal readonly int FirstFrame;
            internal readonly int CheckpointFrame;

            internal DeliveryRange(int firstFrame, int checkpointFrame)
            {
                FirstFrame = firstFrame;
                CheckpointFrame = checkpointFrame;
            }
        }

        /// <summary>
        /// 编辑器游标的导航索引。切换同用例产物时按命令、交付 Tick 和出现次数匹配，
        /// 不依赖两份产物拥有同样数量的重演步骤。
        /// </summary>
        internal sealed class Timeline
        {
            private readonly string _caseId;
            internal IReadOnlyList<Frame> Frames { get; }
            internal IReadOnlyList<DeliveryRange> Deliveries { get; }
            internal IReadOnlyList<SkillAuthorityDelivery> AuthorityDeliveries { get; }

            internal Timeline(string caseId, IReadOnlyList<Frame> frames, IReadOnlyList<DeliveryRange> deliveries,
                IReadOnlyList<SkillAuthorityDelivery> authorityDeliveries)
            {
                _caseId = caseId;
                Frames = frames;
                Deliveries = deliveries;
                AuthorityDeliveries = authorityDeliveries;
            }

            /// <summary>
            /// 提取同一次交付的旧预测与发布帧，不把恢复基线或未发布的候选当成发布结果。
            /// </summary>
            internal (Frame Before, Frame Published)? GetPublicationPair(int deliveryTick)
            {
                if (Frames.Count == 0) return null;
                var offset = (long)deliveryTick - Frames[0].Point.DeliveryTick;
                if (offset < 0 || offset >= Deliveries.Count) return null;
                var delivery = Deliveries[(int)offset];
                var before = Frames[delivery.FirstFrame];
                var published = Frames[delivery.CheckpointFrame];
                if (before.Phase != FramePhase.BeforePublication || published.Phase != FramePhase.Checkpoint ||
                    published.Point.DeliveryTick != deliveryTick) return null;
                return (before, published);
            }

            internal int? FindMatchingCheckpoint(Timeline previous, int previousFrame)
            {
                if (!string.Equals(_caseId, previous._caseId, StringComparison.Ordinal) ||
                    previousFrame < 0 || previousFrame >= previous.Frames.Count)
                    return null;

                var source = previous.Frames[previousFrame];
                var ordinal = 0;
                for (var index = 0; index < source.DeliveryIndex; index++)
                    if (SameDelivery(source.Point, previous.Frames[previous.Deliveries[index].CheckpointFrame].Point))
                        ordinal++;

                foreach (var delivery in Deliveries)
                    if (SameDelivery(source.Point, Frames[delivery.CheckpointFrame].Point) && ordinal-- == 0)
                        return delivery.CheckpointFrame;

                return null;
            }

            private static bool SameDelivery(Checkpoint left, Checkpoint right) =>
                left.DeliveryTick == right.DeliveryTick && string.Equals(left.Command, right.Command, StringComparison.Ordinal);
        }
    }
}
