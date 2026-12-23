using System;
using AbilityKit.Demo.Moba;

namespace AbilityKit.Demo.Moba.Services.Projectile.Launch
{
    /// <summary>
    /// 标记供外部程序集扫描的投射物发射序列；内置工厂由注册表显式装配。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class MobaProjectileEmitterAttribute : Attribute
    {
        public MobaProjectileEmitterAttribute(ProjectileEmitterType emitterType)
        {
            EmitterType = emitterType;
        }

        public ProjectileEmitterType EmitterType { get; }
        public int Priority { get; set; }
        public bool IsDefault { get; set; }
    }
}
