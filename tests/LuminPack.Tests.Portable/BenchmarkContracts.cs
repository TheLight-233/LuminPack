using LuminPack.Attribute;
using LuminPackBenchmark;

[assembly: LuminPackable(typeof(SimpleClass))]
[assembly: LuminPackable(typeof(CharacterSaveData))]
[assembly: LuminPackable(typeof(IFoo))]
[assembly: LuminPackable(typeof(ItemBase))]
[assembly: LuminPackable(typeof(SkillBase))]
[assembly: LuminPackable(typeof(EventLogBase))]
[assembly: LuminPackable(typeof(Transform))]
[assembly: LuminPackable(typeof(CharacterStats))]
[assembly: LuminPackable(typeof(GuildInfo))]
[assembly: LuminPackable(typeof(ActiveBuff))]
[assembly: LuminPackable(typeof(Envelope<>))]
