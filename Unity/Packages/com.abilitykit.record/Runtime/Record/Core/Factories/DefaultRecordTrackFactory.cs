using System;

namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 复用容器中的事件轨道，写入端可按配置补建缺失的默认轨道。
    /// </summary>
    public sealed class DefaultRecordTrackFactory : IRecordTrackWriterFactory, IRecordTrackReaderFactory
    {
        /// <summary>
        /// 返回现有轨道的写入器或为已启用的缺失默认轨道创建写入器；缺少事件集合时一并初始化。
        /// </summary>
        public bool TryCreateWriter(RecordContainer container, RecordTrackId trackId, RecordProfile profile, out IEventTrackWriter writer)
        {
            writer = null;
            if (container == null) return false;
            if (container.Tracks == null) return false;

            if (!container.Tracks.TryGetValue(trackId, out var track) || track == null)
            {
                if (profile == null) return false;

                track = CreateDefaultTrack(trackId, profile);
                if (track == null) return false;
                container.Tracks[trackId] = track;
            }

            if (track.Events == null) track.Events = new EventTrack();
            writer = track.Events;
            return true;
        }

        /// <summary>
        /// 仅打开已有轨道的已有事件集合，查不到时返回假，不改变容器。
        /// </summary>
        public bool TryCreateReader(RecordContainer container, RecordTrackId trackId, out IEventTrackReader reader)
        {
            reader = null;
            if (container == null) return false;
            if (container.Tracks == null) return false;

            if (!container.Tracks.TryGetValue(trackId, out var track) || track == null) return false;
            if (track.Events == null) return false;

            reader = track.Events;
            return true;
        }

        private static RecordTrack CreateDefaultTrack(RecordTrackId trackId, RecordProfile profile)
        {
            /*
             * 仅允许按配置自动创建三条约定的默认轨道；自定义轨道应预先加入容器。
             */
            var inputsId = RecordTrackId.FromName(RecordTrackNames.Inputs);
            var hashId = RecordTrackId.FromName(RecordTrackNames.StateHash);
            var snapsId = RecordTrackId.FromName(RecordTrackNames.Snapshots);

            if (trackId == inputsId)
            {
                if (!profile.EnableInputs) return null;
                return new RecordTrack { Id = trackId, Version = 1, Schema = RecordTrackNames.Inputs, Events = new EventTrack() };
            }

            if (trackId == hashId)
            {
                if (!profile.EnableStateHash) return null;
                return new RecordTrack { Id = trackId, Version = 1, Schema = RecordTrackNames.StateHash, Events = new EventTrack() };
            }

            if (trackId == snapsId)
            {
                if (!profile.EnableSnapshots) return null;
                return new RecordTrack { Id = trackId, Version = 1, Schema = RecordTrackNames.Snapshots, Events = new EventTrack() };
            }

            return null;
        }
    }
}
