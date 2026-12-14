using System;

namespace AbilityKit.Demo.Moba.Systems
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = true, Inherited = false)]
    public sealed class MobaTriggerEventAttribute : Attribute
    {
        public string EventIdOrPrefix { get; }
        public Type ArgsType { get; }
        public bool IsPrefix { get; }

        public MobaTriggerEventAttribute(string eventIdOrPrefix, Type argsType, bool isPrefix = false)
        {
            EventIdOrPrefix = eventIdOrPrefix;
            ArgsType = argsType;
            IsPrefix = isPrefix;
        }
    }
}
