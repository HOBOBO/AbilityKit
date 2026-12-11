namespace NBC.ActionEditor
{
    /// <summary>
    /// 在普通轨道更新后按绝对时间采样，不依赖进入或退出打点。
    /// </summary>
    public interface ITimelineSampledPreview
    {
        /// <summary>
        /// 采样或隐藏当前画面，并返回是否需要重绘场景。
        /// </summary>
        bool SampleAtTimelineTime(float time);
    }

    public abstract class PreviewBase<T> : PreviewBase where T : IDirectable
    {
        public T clip => (T)directable;
    }

    public abstract class PreviewBase
    {
        public IDirectable directable;

        public void SetTarget(IDirectable t)
        {
            directable = t;
        }

        public virtual void Enter()
        {
        }

        public virtual void Exit()
        {
        }

        public virtual void ReverseEnter()
        {
        }

        public virtual void Reverse()
        {
        }

        /// <summary>Release transient preview resources when the player is reset or closed.</summary>
        public virtual void Dispose()
        {
        }


        public abstract void Update(float time, float previousTime);
    }
}
