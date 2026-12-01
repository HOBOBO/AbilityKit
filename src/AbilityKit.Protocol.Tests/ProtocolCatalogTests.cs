using System.Buffers.Binary;
using System.Text;
using AbilityKit.Protocol.Catalog;
using AbilityKit.Protocol.Generated;
using Xunit;

namespace AbilityKit.Protocol.Tests;

public sealed class ProtocolCatalogTests
{
    [Fact]
    public void Validator_AcceptsDistinctOpcodesAcrossProjects()
    {
        var catalogs = new[]
        {
            Catalog("project-a.room", "project-a", Message("login.request", 100)),
            Catalog("project-b.room", "project-b", Message("login.request", 101))
        };

        var result = ProtocolCatalogValidator.Validate(catalogs);

        Assert.True(result.IsValid);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Validator_RejectsSharedTransportPushConflictAcrossProjects()
    {
        var catalogs = new[]
        {
            Catalog("project-a.room", "project-a", Push("snapshot.push", 9002)),
            Catalog("project-b.battle", "project-b", Push("catch-up.push", 9002))
        };

        var result = ProtocolCatalogValidator.Validate(catalogs);

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP030");
    }

    [Fact]
    public void Validator_AllowsRequestAndResponseToShareOpCode()
    {
        var request = Request("login.request", 100, "login.response");
        var response = new ProtocolMessageDefinition(
            "login.response",
            100,
            ProtocolDirection.ServerToClient,
            ProtocolPacketKind.Response,
            "Payload",
            "protobuf");

        var result = ProtocolCatalogValidator.Validate(
            Catalog("project-a.room", "project-a", request, response));

        Assert.True(result.IsValid);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Validator_RejectsDuplicateCatalogMessageIdAndTransportKey()
    {
        var duplicateMessages = Catalog(
            "project-a.room",
            "project-a",
            Message("login.request", 100),
            Message("login.request", 100));

        var result = ProtocolCatalogValidator.Validate(new[] { duplicateMessages, duplicateMessages });

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP002");
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP012");
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP019");
    }

    [Fact]
    public void Validator_RejectsInvalidResponseSchemaRangeAndSampleRate()
    {
        var request = new ProtocolMessageDefinition(
            "login.request",
            100,
            ProtocolDirection.ClientToServer,
            ProtocolPacketKind.Request,
            "LoginRequest",
            "protobuf",
            responseId: "missing.response",
            minimumSchemaVersion: 2,
            maximumSchemaVersion: 1,
            captureSampleRate: 1.1d);

        var result = ProtocolCatalogValidator.Validate(Catalog("project-a.room", "project-a", request));

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP016");
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP018");
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP023");
    }

    [Fact]
    public void BuiltInRegistry_DistinguishesRequestAndResponseSharingAnOpCode()
    {
        var registry = BuiltInProtocolCatalogs.CreateRegistry();
        var requestKey = new ProtocolMessageKey(
            "abilitykit.room",
            100,
            ProtocolDirection.ClientToServer,
            ProtocolPacketKind.Request);
        var responseKey = new ProtocolMessageKey(
            "abilitykit.room",
            100,
            ProtocolDirection.ServerToClient,
            ProtocolPacketKind.Response);

        Assert.True(registry.TryGetMessage(in requestKey, out var request));
        Assert.True(registry.TryGetMessage(in responseKey, out var response));
        Assert.Equal("guest-login.request", request!.Id);
        Assert.Equal("guest-login.response", response!.Id);
    }

    [Fact]
    public void DecoderRegistry_ReturnsDecodedValueAndContainsDecoderFailures()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        registry.Register("project-a.room", "login.response", payload => payload.Count);
        registry.Register("project-a.room", "broken.response", _ => throw new InvalidDataException("invalid payload"));

        var decoded = registry.Decode(
            "project-a.room",
            "login.response",
            new ArraySegment<byte>(new byte[] { 1, 2, 3 }));
        var failed = registry.Decode("project-a.room", "broken.response", default);
        var missing = registry.Decode("project-a.room", "missing.response", default);

        Assert.True(decoded.Success);
        Assert.Equal(3, decoded.Value);
        Assert.False(failed.Success);
        Assert.Equal("invalid payload", failed.Error);
        Assert.False(missing.Success);
        Assert.Equal("No payload decoder is registered.", missing.Error);
        Assert.Equal(ProtocolDecodeFailureKind.DecoderException, failed.FailureKind);
        Assert.Equal(ProtocolDecodeFailureKind.DecoderNotRegistered, missing.FailureKind);
    }

    [Fact]
    public void CatalogRegistry_LooksUpMessagesByBothIdentityComponents()
    {
        var registry = new ProtocolCatalogRegistry();
        var first = Message("lobby/join.request", 100);
        var second = Message("join.request", 101);
        registry.Register(Catalog("rooms", "test", first));

        Assert.False(registry.TryGetMessage("rooms/lobby", "join.request", out _));
        registry.Register(Catalog("rooms/lobby", "test", second));

        Assert.True(registry.TryGetMessage("rooms", "lobby/join.request", out var firstResult));
        Assert.True(registry.TryGetMessage("rooms/lobby", "join.request", out var secondResult));
        Assert.Same(first, firstResult);
        Assert.Same(second, secondResult);
    }

    [Fact]
    public void DecoderRegistry_RegistersAndDecodesByBothIdentityComponents()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        registry.Register("rooms", "lobby/join.request", _ => "first");

        Assert.False(registry.IsRegistered("rooms/lobby", "join.request"));
        Assert.Equal(ProtocolDecodeFailureKind.DecoderNotRegistered,
            registry.Decode("rooms/lobby", "join.request", default).FailureKind);
        Assert.True(registry.TryRegister("rooms/lobby", "join.request", _ => "second"));
        Assert.False(registry.TryRegister("rooms/lobby", "join.request", _ => "replacement"));
        Assert.Throws<InvalidOperationException>(() =>
            registry.Register("rooms/lobby", "join.request", _ => "replacement"));

        Assert.Equal("first", registry.Decode("rooms", "lobby/join.request", default).Value);
        var second = registry.Decode("rooms/lobby", Message("join.request", 101), default, schemaVersion: 1);
        Assert.True(second.Success);
        Assert.Equal("second", second.Value);
        Assert.False(registry.IsRegistered("Rooms", "lobby/join.request"));
        Assert.False(registry.IsRegistered("rooms/lobby", "Join.request"));
    }

    [Fact]
    public void DecoderRegistry_BoundedDecodeRejectsUnsupportedVersionAndOversizedPayload()
    {
        var registry = new ProtocolPayloadDecoderRegistry();
        registry.Register("project-a.room", "login.response", payload => payload.Count);
        var definition = new ProtocolMessageDefinition(
            "login.response",
            100,
            ProtocolDirection.ServerToClient,
            ProtocolPacketKind.Response,
            "Payload",
            "memorypack",
            minimumSchemaVersion: 2,
            maximumSchemaVersion: 3,
            maximumPayloadBytes: 2);

        var unsupported = registry.Decode(
            "project-a.room",
            definition,
            new ArraySegment<byte>(new byte[] { 1 }),
            schemaVersion: 1);
        var oversized = registry.Decode(
            "project-a.room",
            definition,
            new ArraySegment<byte>(new byte[] { 1, 2, 3 }),
            schemaVersion: 2);
        var decoded = registry.Decode(
            "project-a.room",
            definition,
            new ArraySegment<byte>(new byte[] { 1, 2 }),
            schemaVersion: 3);

        Assert.False(unsupported.Success);
        Assert.Equal(ProtocolDecodeFailureKind.UnsupportedSchemaVersion, unsupported.FailureKind);
        Assert.False(oversized.Success);
        Assert.Equal(ProtocolDecodeFailureKind.PayloadTooLarge, oversized.FailureKind);
        Assert.True(decoded.Success);
        Assert.Equal(2, decoded.Value);
    }

    [Fact]
    public void CatalogRegistry_NegotiatesHighestCompatibleSchemaVersion()
    {
        var catalogs = new ProtocolCatalogRegistry();
        catalogs.Register(new ProtocolCatalogDefinition(
            "project-a.room",
            "project-a",
            "room",
            1,
            "memorypack",
            new[]
            {
                new ProtocolMessageDefinition(
                    "login.request",
                    99,
                    ProtocolDirection.ClientToServer,
                    ProtocolPacketKind.Request,
                    "Payload",
                    "memorypack",
                    responseId: "login.response",
                    minimumSchemaVersion: 2,
                    maximumSchemaVersion: 4),
                new ProtocolMessageDefinition(
                    "login.response",
                    100,
                    ProtocolDirection.ServerToClient,
                    ProtocolPacketKind.Response,
                    "Payload",
                    "memorypack",
                    minimumSchemaVersion: 2,
                    maximumSchemaVersion: 4)
            }));

        Assert.True(catalogs.TryNegotiateSchemaVersion(
            "project-a.room",
            "login.response",
            3,
            6,
            out var selected));
        Assert.Equal(4, selected);
        Assert.False(catalogs.TryNegotiateSchemaVersion(
            "project-a.room",
            "login.response",
            5,
            6,
            out _));
    }

    [Fact]
    public void CatalogNegotiator_SelectsCommonVersionsAndReportsIncompatibility()
    {
        var local = CreateNegotiationCatalog(2, 4);
        var remote = CreateNegotiationCatalog(3, 5);

        var result = ProtocolCatalogNegotiator.Negotiate(local, remote);
        Assert.True(result.IsCompatible);
        Assert.True(result.TryGetSchemaVersion("login.request", out var selected));
        Assert.Equal(4, selected);

        var incompatible = ProtocolCatalogNegotiator.Negotiate(
            local,
            CreateNegotiationCatalog(5, 6));
        Assert.False(incompatible.IsCompatible);
        Assert.Equal(
            ProtocolCatalogNegotiationFailureKind.SchemaVersionMismatch,
            incompatible.FailureKind);
        Assert.Contains("login.request", incompatible.IncompatibleMessageIds);
    }

    [Fact]
    public void CatalogNegotiationSession_ResetsPerConnectionAndStoresSelection()
    {
        var session = new ProtocolCatalogNegotiationSession(CreateNegotiationCatalog(1, 3));
        Assert.Equal(ProtocolCatalogNegotiationState.Pending, session.State);
        Assert.False(session.IsNegotiated);

        var result = session.ApplyRemoteCatalog(CreateNegotiationCatalog(2, 4));
        Assert.True(result.IsCompatible);
        Assert.Equal(ProtocolCatalogNegotiationState.Negotiated, session.State);
        Assert.Equal(3, session.Result!.SelectedSchemaVersions["login.request"]);

        session.Reset(12);
        Assert.Equal(ProtocolCatalogNegotiationState.Pending, session.State);
        Assert.Equal(12, session.ConnectionGeneration);
        Assert.Null(session.Result);
    }

    private static ProtocolCatalogDefinition CreateNegotiationCatalog(
        int minimumSchemaVersion,
        int maximumSchemaVersion)
    {
        return new ProtocolCatalogDefinition(
            "project-a.room", "project-a", "room", 1, "memorypack",
            new[]
            {
                new ProtocolMessageDefinition(
                    "login.request", 99, ProtocolDirection.ClientToServer,
                    ProtocolPacketKind.Request, "Payload", "memorypack",
                    minimumSchemaVersion: minimumSchemaVersion,
                    maximumSchemaVersion: maximumSchemaVersion)
            });
    }

    [Fact]
    public void DecoderRegistry_TryRegister_IsAtomicAndIdempotent()
    {
        var registry = new ProtocolPayloadDecoderRegistry();

        Assert.True(registry.TryRegister("project-a.room", "login.response", _ => "first"));
        Assert.False(registry.TryRegister("project-a.room", "login.response", _ => "second"));
        Assert.True(registry.IsRegistered("project-a.room", "login.response"));
        Assert.False(registry.IsRegistered("project-a.room", "missing.response"));

        var decoded = registry.Decode("project-a.room", "login.response", default);
        Assert.True(decoded.Success);
        Assert.Equal("first", decoded.Value);
    }

    [Fact]
    public void BuiltInCatalogs_ValidateCleanly()
    {
        var result = ProtocolCatalogValidator.Validate(BuiltInProtocolCatalogs.All);

        Assert.True(result.IsValid);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void CatalogAdvertisementCodec_RoundTripsMultipleCatalogsDeterministically()
    {
        var advertisement = ProtocolCatalogAdvertisement.FromCatalogs(BuiltInProtocolCatalogs.All);

        var encoded = ProtocolCatalogAdvertisementCodec.Encode(advertisement);
        Assert.True(ProtocolCatalogAdvertisementCodec.TryDecode(encoded, out var decoded, out var error), error);
        Assert.NotNull(decoded);
        Assert.Equal(
            advertisement.Catalogs.Select(catalog => catalog.CatalogId),
            decoded!.Catalogs.Select(catalog => catalog.CatalogId));
        Assert.Equal(encoded, ProtocolCatalogAdvertisementCodec.Encode(decoded));
        Assert.Equal("abilitykit.system", decoded.Catalogs.Single(catalog => catalog.CatalogId == "abilitykit.system").CatalogId);
    }

    [Fact]
    public void CatalogAdvertisementCodec_RejectsTruncationAndConfiguredBounds()
    {
        var advertisement = ProtocolCatalogAdvertisement.FromCatalogs(BuiltInProtocolCatalogs.All);
        var encoded = ProtocolCatalogAdvertisementCodec.Encode(advertisement);

        Assert.False(ProtocolCatalogAdvertisementCodec.TryDecode(
            encoded.AsSpan(0, encoded.Length - 1), out _, out var truncatedError));
        Assert.Contains("Truncated", truncatedError, StringComparison.OrdinalIgnoreCase);
        Assert.False(ProtocolCatalogAdvertisementCodec.TryDecode(
            encoded,
            out _,
            out var boundError,
            new ProtocolCatalogAdvertisementDecodeOptions(maximumPayloadBytes: encoded.Length - 1)));
        Assert.Contains("exceeds", boundError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CatalogAdvertisementCodec_DecodesVersion1PayloadWithDefaultedFields()
    {
        var advertisement = ProtocolCatalogAdvertisement.FromCatalogs(new[]
        {
            BuiltInProtocolCatalogs.All.Single(catalog => catalog.CatalogId == "abilitykit.room")
        });

        var legacyPayload = EncodeVersion1(advertisement);

        Assert.True(ProtocolCatalogAdvertisementCodec.TryDecode(legacyPayload, out var decoded, out var error), error);
        Assert.NotNull(decoded);

        var source = advertisement.Catalogs.Single();
        var restored = decoded!.Catalogs.Single();
        Assert.Equal(source.CatalogId, restored.CatalogId);
        Assert.Equal(source.ProjectId, restored.ProjectId);
        Assert.Equal(source.Domain, restored.Domain);
        Assert.Equal(source.Messages.Count, restored.Messages.Count);

        // Version 1 carried no response id, capture sample rate or sensitive field list.
        // They must come back defaulted rather than making the payload undecodable.
        foreach (var message in restored.Messages)
        {
            Assert.Equal(string.Empty, message.ResponseId);
            Assert.Equal(1d, message.CaptureSampleRate);
            Assert.Empty(message.SensitiveFields);
        }
    }

    [Fact]
    public void CatalogRegistry_NegotiatesSharedCatalogsFromAdvertisement()
    {
        var registry = BuiltInProtocolCatalogs.CreateRegistry();
        var remote = ProtocolCatalogAdvertisement.FromCatalogs(new[]
        {
            BuiltInProtocolCatalogs.All.Single(catalog => catalog.CatalogId == "abilitykit.room")
        });

        Assert.True(registry.TryNegotiateAdvertisement(remote, out var result));
        Assert.NotNull(result);
        Assert.True(result!.TryGetCatalogResult("abilitykit.room", out var roomResult));
        Assert.True(roomResult!.IsCompatible);
    }

    [Fact]
    public void Validator_RejectsCrossCatalogOpCodeConflictWithinSameProject()
    {
        var battle = Catalog("project-a.battle", "project-a", Message("login.event", 100));
        var room = Catalog("project-a.room", "project-a", Message("login.event", 100));

        var result = ProtocolCatalogValidator.Validate(new[] { battle, room });

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP030");
    }

    [Fact]
    public void Validator_RejectsUnknownDefaultAndMessageCodec()
    {
        var message = new ProtocolMessageDefinition(
            "login.event",
            100,
            ProtocolDirection.ClientToServer,
            ProtocolPacketKind.Event,
            "Payload",
            "json");
        var catalog = new ProtocolCatalogDefinition("project-a.room", "project-a", "room", 1, "json", new[] { message });

        var result = ProtocolCatalogValidator.Validate(catalog);

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP031");
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP032");
    }

    [Fact]
    public void Validator_AcceptsCodecRegisteredInOptions()
    {
        var options = new ProtocolCatalogValidationOptions(new[] { "avro" });
        var message = new ProtocolMessageDefinition(
            "login.event",
            100,
            ProtocolDirection.ClientToServer,
            ProtocolPacketKind.Event,
            "Payload",
            "avro");
        var catalog = new ProtocolCatalogDefinition("project-a.room", "project-a", "room", 1, "avro", new[] { message });

        var result = ProtocolCatalogValidator.Validate(catalog, options);

        Assert.True(result.IsValid);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Validator_RejectsResponseIdOnNonRequest()
    {
        var push = new ProtocolMessageDefinition(
            "state.push",
            100,
            ProtocolDirection.ServerToClient,
            ProtocolPacketKind.Push,
            "Payload",
            "protobuf",
            responseId: "someone.response");

        var result = ProtocolCatalogValidator.Validate(Catalog("project-a.room", "project-a", push));

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP025");
    }

    [Fact]
    public void Validator_RejectsOrphanResponse()
    {
        var response = new ProtocolMessageDefinition(
            "login.response",
            100,
            ProtocolDirection.ServerToClient,
            ProtocolPacketKind.Response,
            "Payload",
            "protobuf");

        var result = ProtocolCatalogValidator.Validate(Catalog("project-a.room", "project-a", response));

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP026");
    }

    [Fact]
    public void Validator_RejectsResponseSharedByMultipleRequests()
    {
        var response = new ProtocolMessageDefinition(
            "login.response",
            200,
            ProtocolDirection.ServerToClient,
            ProtocolPacketKind.Response,
            "Payload",
            "protobuf");
        var catalog = Catalog(
            "project-a.room",
            "project-a",
            Request("login-a.request", 100, "login.response"),
            Request("login-b.request", 101, "login.response"),
            response);

        var result = ProtocolCatalogValidator.Validate(catalog);

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP026");
    }

    [Fact]
    public void Validator_RejectsNonOverlappingResponseSchemaVersions()
    {
        var request = new ProtocolMessageDefinition(
            "login.request",
            100,
            ProtocolDirection.ClientToServer,
            ProtocolPacketKind.Request,
            "Payload",
            "protobuf",
            responseId: "login.response",
            minimumSchemaVersion: 1,
            maximumSchemaVersion: 1);
        var response = new ProtocolMessageDefinition(
            "login.response",
            100,
            ProtocolDirection.ServerToClient,
            ProtocolPacketKind.Response,
            "Payload",
            "protobuf",
            minimumSchemaVersion: 2,
            maximumSchemaVersion: 3);

        var result = ProtocolCatalogValidator.Validate(Catalog("project-a.room", "project-a", request, response));

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP027");
    }

    [Fact]
    public void MetadataRegistry_CatalogBackedViewProjectsCanonicalDefinitions()
    {
        var message = new ProtocolMessageDefinition(
            "state.push",
            101,
            ProtocolDirection.ServerToClient,
            ProtocolPacketKind.Push,
            "Project.StatePush",
            "protobuf",
            ProtocolReliability.Realtime,
            minimumSchemaVersion: 2,
            maximumSchemaVersion: 4,
            maximumPayloadBytes: 4096,
            captureSampleRate: 0.25d,
            sensitiveFields: new[] { "token" });
        var catalogs = new ProtocolCatalogRegistry();
        catalogs.Register(Catalog("project-a.room", "project-a", message));
        var metadata = ProtocolStaticRegistry.Create(
            catalogs,
            new Dictionary<string, string>
            {
                ["project-a.room/state.push"] = "room.protocol.yaml"
            });

        Assert.True(metadata.IsCatalogBacked);
        Assert.True(metadata.TryGet("project-a.room", "state.push", out var projected));
        Assert.Equal("Project.StatePush", projected!.PayloadType);
        Assert.Equal(ProtocolReliability.Realtime, projected.Reliability);
        Assert.Equal(2, projected.MinimumSchemaVersion);
        Assert.Equal(4, projected.MaximumSchemaVersion);
        Assert.Equal(4096, projected.MaximumPayloadBytes);
        Assert.Equal(0.25d, projected.CaptureSampleRate);
        Assert.Equal(new[] { "token" }, projected.SensitiveFields);
        Assert.Equal("room.protocol.yaml", projected.Source);
        Assert.Single(metadata.FindByOpCode(101));
        Assert.Single(metadata.All);
    }

    [Fact]
    public void MetadataRegistry_CatalogBackedViewTracksLaterCatalogRegistrationsAndIsReadOnly()
    {
        var catalogs = new ProtocolCatalogRegistry();
        var metadata = ProtocolStaticRegistry.Create(catalogs);

        catalogs.Register(Catalog("project-a.room", "project-a", Message("state.event", 102)));

        Assert.True(metadata.TryGet("project-a.room", "state.event", out _));
        Assert.Throws<InvalidOperationException>(() => metadata.Register(
            new ProtocolMessageMetadata(
                "project-a.room",
                "other.event",
                103,
                ProtocolDirection.ClientToServer,
                ProtocolPacketKind.Event,
                "Payload",
                "protobuf",
                ProtocolReliability.Reliable,
                null,
                string.Empty)));
    }

    [Fact]
    public void Validator_RejectsMalformedPayloadType()
    {
        var message = new ProtocolMessageDefinition(
            "login.event",
            100,
            ProtocolDirection.ClientToServer,
            ProtocolPacketKind.Event,
            "Payload Type",
            "protobuf");

        var result = ProtocolCatalogValidator.Validate(Catalog("project-a.room", "project-a", message));

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, item => item.Code == "AKP033");
    }

    private static ProtocolMessageDefinition Request(string id, uint opCode, string responseId) =>
        new(
            id,
            opCode,
            ProtocolDirection.ClientToServer,
            ProtocolPacketKind.Request,
            "Payload",
            "protobuf",
            responseId: responseId);

    private static ProtocolMessageDefinition Push(string id, uint opCode) =>
        new(
            id,
            opCode,
            ProtocolDirection.ServerToClient,
            ProtocolPacketKind.Push,
            "Payload",
            "protobuf");

    private static ProtocolCatalogDefinition Catalog(
        string catalogId,
        string projectId,
        params ProtocolMessageDefinition[] messages) =>
        new(catalogId, projectId, "room", 1, "protobuf", messages);

    private static ProtocolMessageDefinition Message(string id, uint opCode) =>
        new(
            id,
            opCode,
            ProtocolDirection.ClientToServer,
            ProtocolPacketKind.Event,
            "Payload",
            "protobuf");

    /// <summary>
    /// Writes the version 1 advertisement layout by hand, so the decoder's
    /// backward-compatibility path stays covered after the version 2 bump.
    /// Do not "simplify" this by calling the encoder - the encoder only emits the
    /// current version, and a round trip through it would test nothing.
    /// </summary>
    private static byte[] EncodeVersion1(ProtocolCatalogAdvertisement advertisement)
    {
        var bytes = new List<byte>();
        AppendUInt32(bytes, 0x41434B41u); // "AKCA"
        AppendUInt16(bytes, 1);
        AppendUInt16(bytes, (ushort)advertisement.Catalogs.Count);
        foreach (var catalog in advertisement.Catalogs)
        {
            AppendString(bytes, catalog.CatalogId);
            AppendString(bytes, catalog.ProjectId);
            AppendString(bytes, catalog.Domain);
            AppendUInt32(bytes, unchecked((uint)catalog.Revision));
            AppendString(bytes, catalog.DefaultCodec);
            AppendUInt16(bytes, (ushort)catalog.Messages.Count);
            foreach (var message in catalog.Messages)
            {
                AppendString(bytes, message.Id);
                AppendUInt32(bytes, message.OpCode);
                bytes.Add((byte)message.Direction);
                bytes.Add((byte)message.Kind);
                AppendString(bytes, message.PayloadType);
                AppendString(bytes, message.Codec);
                bytes.Add((byte)message.Reliability);
                AppendUInt32(bytes, unchecked((uint)message.MinimumSchemaVersion));
                AppendUInt32(bytes, unchecked((uint)message.MaximumSchemaVersion));
                AppendUInt32(bytes, unchecked((uint)message.MaximumPayloadBytes));
            }
        }
        return bytes.ToArray();
    }

    private static void AppendString(List<byte> bytes, string value)
    {
        var encoded = Encoding.UTF8.GetBytes(value);
        AppendUInt16(bytes, (ushort)encoded.Length);
        bytes.AddRange(encoded);
    }

    private static void AppendUInt16(List<byte> bytes, ushort value)
    {
        Span<byte> buffer = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }

    private static void AppendUInt32(List<byte> bytes, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        bytes.AddRange(buffer.ToArray());
    }
}
