using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Profiling;
using Robust.Shared.Timing;

namespace Robust.Shared.Tests.Profiling;

[TestFixture, TestOf(typeof(ProfManager))]
internal sealed class ProfManagerTest
{
    [Test]
    public void ScopesOpenedBeforeEnablingDoNotWriteSamples()
    {
        var dependencies = new DependencyCollection();
        dependencies.Register<IConfigurationManager, ConfigurationManager>();
        dependencies.Register<IGameTiming, GameTiming>();
        dependencies.Register<ILogManager, LogManager>();
        dependencies.Register<ProfManager, ProfManager>();
        dependencies.BuildGraph();

        try
        {
            var cfg = (ConfigurationManager) dependencies.Resolve<IConfigurationManager>();
            cfg.Initialize(true);
            cfg.LoadCVarsFromAssembly(typeof(CVars).Assembly);
            cfg.SetCVar(CVars.ProfEnabled, false);
            var profiler = dependencies.Resolve<ProfManager>();
            profiler.Initialize();

            var start = profiler.Buffer.LogWriteOffset;
            using (profiler.Frame("frame"))
            using (profiler.Group("group"))
            using (profiler.Value("value"))
                cfg.SetCVar(CVars.ProfEnabled, true);

            Assert.That(profiler.Buffer.LogWriteOffset, Is.EqualTo(start));

            using (profiler.Frame("frame"))
            using (profiler.Group("group"))
            using (profiler.Value("value"))
            {
            }

            Assert.That(profiler.Buffer.LogWriteOffset, Is.EqualTo(start + 5));
            Assert.Multiple(() =>
            {
                Assert.That(profiler.Buffer.Log(start + 2).Type, Is.EqualTo(ProfLogType.Value));
                Assert.That(profiler.Buffer.Log(start + 3).Type, Is.EqualTo(ProfLogType.GroupEnd));
                Assert.That(profiler.Buffer.Log(start + 3).GroupEnd.StartIndex, Is.EqualTo(start + 1));
                Assert.That(profiler.Buffer.Log(start + 4).Type, Is.EqualTo(ProfLogType.GroupEnd));
                Assert.That(profiler.Buffer.Log(start + 4).GroupEnd.StartIndex, Is.EqualTo(start));
            });
        }
        finally
        {
            dependencies.Clear();
        }
    }
}
