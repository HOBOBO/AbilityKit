using System;
using System.Collections.Generic;
using System.Text;
using AbilityKit.Ability.FrameSync;
using Newtonsoft.Json;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 使用 UTF-8 JSON 保存容器，事件字节负载以 Base64 文本表示。
    /// </summary>
    public sealed class JsonRecordContainerSerializer : IRecordContainerSerializer
    {
        /// <summary>
        /// 生成带缩进的 JSON 字节；不额外按轨道或帧排序，空容器引用编码成 JSON 空值。
        /// </summary>
        public byte[] Serialize(RecordContainer container)
        {
            var dto = ToDto(container);
            var json = JsonConvert.SerializeObject(dto, Formatting.Indented);
            return Encoding.UTF8.GetBytes(json);
        }

        /// <summary>
        /// 从 UTF-8 JSON 重建轨道；无数据或 JSON 空值返回空引用，解析和 Base64 错误向外传播。
        /// </summary>
        public RecordContainer Deserialize(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            var json = Encoding.UTF8.GetString(data);
            var dto = JsonConvert.DeserializeObject<RecordContainerDto>(json);
            return FromDto(dto);
        }

        private static RecordContainerDto ToDto(RecordContainer container)
        {
            if (container == null) return null;

            var dto = new RecordContainerDto
            {
                Meta = container.Meta,
                Tracks = new List<RecordTrackDto>()
            };

            if (container.Tracks != null)
            {
                foreach (var kv in container.Tracks)
                {
                    var t = kv.Value;
                    if (t == null) continue;

                    var trackDto = new RecordTrackDto
                    {
                        Id = t.Id.Value,
                        Version = t.Version,
                        Schema = t.Schema,
                        Events = new List<RecordEventDto>()
                    };

                    var eventsByFrame = t.Events != null ? t.Events.Export() : null;
                    if (eventsByFrame != null)
                    {
                        foreach (var fe in eventsByFrame)
                        {
                            var list = fe.Value;
                            if (list == null) continue;
                            for (int i = 0; i < list.Count; i++)
                            {
                                var e = list[i];
                                trackDto.Events.Add(new RecordEventDto
                                {
                                    Frame = e.Frame.Value,
                                    EventType = e.EventType.Value,
                                    PayloadBase64 = e.Payload != null && e.Payload.Length > 0 ? Convert.ToBase64String(e.Payload) : string.Empty,
                                });
                            }
                        }
                    }

                    dto.Tracks.Add(trackDto);
                }
            }

            return dto;
        }

        private static RecordContainer FromDto(RecordContainerDto dto)
        {
            if (dto == null) return null;

            var container = new RecordContainer
            {
                Meta = dto.Meta,
                Tracks = new Dictionary<RecordTrackId, RecordTrack>()
            };

            if (dto.Tracks != null)
            {
                for (int i = 0; i < dto.Tracks.Count; i++)
                {
                    var t = dto.Tracks[i];
                    if (t == null) continue;

                    var track = new RecordTrack
                    {
                        Id = new RecordTrackId(t.Id),
                        Version = t.Version,
                        Schema = t.Schema,
                        Events = new EventTrack(),
                    };

                    if (t.Events != null)
                    {
                        for (int j = 0; j < t.Events.Count; j++)
                        {
                            var e = t.Events[j];
                            if (e == null) continue;

                            var payload = string.IsNullOrEmpty(e.PayloadBase64)
                                ? Array.Empty<byte>()
                                : Convert.FromBase64String(e.PayloadBase64);

                            track.Events.Append(new FrameIndex(e.Frame), new RecordEventType(e.EventType), payload);
                        }
                    }

                    container.Tracks[track.Id] = track;
                }
            }

            return container;
        }

        /// <summary>
        /// 容器的 JSON 中间表示，以列表存放轨道条目。
        /// </summary>
        [Serializable]
        private sealed class RecordContainerDto
        {
            public Dictionary<string, object> Meta;
            public List<RecordTrackDto> Tracks;
        }

        /// <summary>
        /// 单条轨道的 JSON 中间表示，携带格式描述及展开的事件列表。
        /// </summary>
        [Serializable]
        private sealed class RecordTrackDto
        {
            public int Id;
            public int Version;
            public string Schema;
            public List<RecordEventDto> Events;
        }

        /// <summary>
        /// 轨道事件的 JSON 中间表示，字节负载由 Base64 字符串携带。
        /// </summary>
        [Serializable]
        private sealed class RecordEventDto
        {
            public int Frame;
            public int EventType;
            public string PayloadBase64;
        }
    }
}
