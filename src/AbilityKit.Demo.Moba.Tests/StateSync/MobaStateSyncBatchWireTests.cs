using System;
using System.Linq;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;
using MemoryPack;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

public sealed class MobaStateSyncBatchWireTests
{
    [Fact]
    public void Admission_response_is_bounded_and_does_not_substitute_for_execution_terminal()
    {
        var response = new MobaStateSyncInputBatchResponse {
            Admitted = true, RequestedTick = 20, AdmissionTick = 12, ServerTick = 11, Status = "queued" };
        var bytes = MemoryPackSerializer.Serialize(response);
        var decoded = MobaStateSyncInputBatchCodec.DecodeResponse(bytes);
        Assert.True(decoded.Admitted);
        Assert.Equal(20, decoded.RequestedTick);
        Assert.Equal(12, decoded.AdmissionTick);
        Assert.Equal(11, decoded.ServerTick);
        Assert.ThrowsAny<Exception>(() => MobaStateSyncInputBatchCodec.DecodeResponse(bytes[..^1]));
        Assert.ThrowsAny<Exception>(() => MobaStateSyncInputBatchCodec.DecodeResponse([.. bytes, 0]));
        response.Status = new string('x', 129);
        Assert.ThrowsAny<Exception>(() => MobaStateSyncInputBatchCodec.DecodeResponse(MemoryPackSerializer.Serialize(response)));
        response.Status = "queued";
        response.ServerTick = -1;
        Assert.ThrowsAny<Exception>(() => MobaStateSyncInputBatchCodec.DecodeResponse(MemoryPackSerializer.Serialize(response)));
    }

    private static MobaStateSyncInputBatchRequest Batch() => new() {
        SessionToken = "local", RoomId = "room", BattleId = "battle", WorldId = 1, PlayerId = 1,
        InputGeneration = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"), ActorId = 1, EntityVersion = 2, RequestedTick = 10,
        Commands = [new() { Sequence = 1, InputOpCode = 3003, Payload = MobaMoveCodec.Serialize(1, 0) },
            new() { Sequence = 2, InputOpCode = 3020, Payload = MemoryPackSerializer.Serialize(new SkillInputEvent {
                Slot = 2, Phase = SkillInputPhase.Press, InputSequence = 2, TargetFrame = 10, EntityVersion = 2 }) }]
    };

    [Fact]
    public void Batch_roundtrip_preserves_order_and_command_golden_bytes()
    {
        var batch = Batch(); var decoded = MobaStateSyncInputBatchCodec.Decode(MobaStateSyncInputBatchCodec.Encode(in batch));
        Assert.Equal(batch.InputGeneration, decoded.InputGeneration);
        Assert.Equal(new long[] { 1, 2 }, decoded.Commands.Select(command => command.Sequence));
        Assert.Equal("030100000000000000BB0B0000080000000000803F00000000",
            Convert.ToHexString(MemoryPackSerializer.Serialize(batch.Commands[0])));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public void Whole_batch_rejects_invalid_last_command_or_envelope(int invalid)
    {
        var batch = Batch();
        switch (invalid)
        {
            case 0: batch.Commands[1].Sequence = 3; break;
            case 1: batch.Commands[1].InputOpCode = 3030; break;
            case 2: batch.RequestedTick++; break;
            case 3: batch.Commands[1].Payload = new byte[1025]; break;
            case 4: batch.Commands = []; break;
            case 5: batch.Commands[1].Payload = MobaMoveCodec.Serialize(float.NaN, 0); batch.Commands[1].InputOpCode = 3003; break;
            case 6: batch.Commands[1].Payload = [..batch.Commands[1].Payload, 0]; break;
        }
        Assert.ThrowsAny<Exception>(() => MobaStateSyncInputBatchCodec.Decode(MemoryPackSerializer.Serialize(batch)));
    }

    [Fact]
    public void Huge_collection_length_truncation_and_trailing_bytes_fail_before_world_access()
    {
        var batch = Batch(); var bytes = MobaStateSyncInputBatchCodec.Encode(in batch);
        Assert.ThrowsAny<Exception>(() => MobaStateSyncInputBatchCodec.Decode(bytes[..^1]));
        Assert.ThrowsAny<Exception>(() => MobaStateSyncInputBatchCodec.Decode([..bytes, 0]));
        /*
         * 第一项的完整黄金字节确定数组位置，不用网络捕获构造非法长度。
         */
        var command = MemoryPackSerializer.Serialize(batch.Commands[0]);
        var at = Enumerable.Range(4, bytes.Length - command.Length - 3)
            .Single(index => bytes.AsSpan(index, command.Length).SequenceEqual(command));
        BitConverter.GetBytes(int.MaxValue).CopyTo(bytes, at - 4);
        Assert.ThrowsAny<Exception>(() => MobaStateSyncInputBatchCodec.Decode(bytes));
    }

    [Fact]
    public void Movement_layout_golden_preserves_independent_presence_and_input_sampling()
    {
        var value = new MobaSkillRecoveryMotionV4 { Policy = [], HasLocomotion = true, LocomotionInputX = .5f,
            LocomotionSpeed = 6, LocomotionPriority = 7, HasMoveInput = true, MoveInputZ = -1 };
        var bytes = MemoryPackSerializer.Serialize(value);
        Assert.Equal(127, bytes.Length); Assert.Equal(33, bytes[0]);
        Assert.Equal("010000003F00000000000000000000C04007000000000000000100000000000080BF", Convert.ToHexString(bytes[93..]));
        Assert.ThrowsAny<Exception>(() => MobaSkillRecoveryExecutionCodec.Decode(bytes));
    }
}
