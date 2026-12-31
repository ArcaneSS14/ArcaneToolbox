using NUnit.Framework;
using Robust.Shared.Configuration;
using Robust.Shared.Exceptions;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Profiling;
using Robust.Shared.Timing;

namespace Robust.Shared.Tests.Timing;

[TestFixture, TestOf(typeof(GameLoop))]
internal sealed class GameLoopProfilingTest
{
    [Test]
    public void FrameIndexRequiresRecordingEnabledAtBothEndpoints()
    {
        var dependencies = new DependencyCollection();
        dependencies.Register<IConfigurationManager, ConfigurationManager>();
        dependencies.Register<IGameTiming, GameTiming>();
        dependencies.Register<ILogManager, LogManager>();
        dependencies.Register<ProfManager, ProfManager>();
        dependencies.Register<IRuntimeLog, RuntimeLog>();
        dependencies.BuildGraph();

        try
        {
            var cfg = (ConfigurationManager) dependencies.Resolve<IConfigurationManager>();
            cfg.Initialize(true);
            cfg.LoadCVarsFromAssembly(typeof(CVars).Assembly);
            cfg.SetCVar(CVars.ProfEnabled, false);
            cfg.SetCVar(CVars.TracyProfEnabled, false);
            var profiler = dependencies.Resolve<ProfManager>();
            profiler.Initialize();

            var timing = dependencies.Resolve<IGameTiming>();
            timing.Paused = true;
            var runtimeLog = dependencies.Resolve<IRuntimeLog>();
            var loop = new GameLoop(
                timing,
                runtimeLog,
                profiler,
                dependencies.Resolve<ILogManager>().GetSawmill("test.loop"),
                new GameLoopOptions(false))
            {
                SleepMode = SleepMode.None
            };

            var toggleInInput = true;
            loop.Input += (_, _) =>
            {
                if (toggleInInput)
                    cfg.SetCVar(CVars.ProfEnabled, !profiler.IsEnabled);
            };
            loop.Render += (_, _) => loop.Running = false;

            var startIndex = profiler.Buffer.IndexWriteOffset;
            loop.Run();
            Assert.That(profiler.IsEnabled, Is.True);
            Assert.That(profiler.Buffer.IndexWriteOffset, Is.EqualTo(startIndex));

            loop.Run();
            Assert.That(profiler.IsEnabled, Is.False);
            Assert.That(profiler.Buffer.IndexWriteOffset, Is.EqualTo(startIndex));

            toggleInInput = false;
            var disabledLog = profiler.Buffer.LogWriteOffset;
            loop.Run();
            Assert.That(profiler.Buffer.IndexWriteOffset, Is.EqualTo(startIndex));
            Assert.That(profiler.Buffer.LogWriteOffset, Is.EqualTo(disabledLog));

            cfg.SetCVar(CVars.ProfEnabled, true);
            var startLog = profiler.Buffer.LogWriteOffset;
            loop.Run();

            Assert.That(profiler.Buffer.IndexWriteOffset, Is.EqualTo(startIndex + 1));
            var index = profiler.Buffer.Index(startIndex);
            var startRecord = profiler.Buffer.Log(startLog);
            var endRecord = profiler.Buffer.Log(profiler.Buffer.LogWriteOffset - 1);
            Assert.Multiple(() =>
            {
                Assert.That(runtimeLog.ExceptionCount, Is.Zero);
                Assert.That(index.Type, Is.EqualTo(ProfIndexType.Frame));
                Assert.That(index.StartPos, Is.EqualTo(startLog));
                Assert.That(index.EndPos, Is.EqualTo(profiler.Buffer.LogWriteOffset));
                Assert.That(startRecord.Type, Is.EqualTo(ProfLogType.Value));
                Assert.That(profiler.GetString(startRecord.Value.StringId), Is.EqualTo(GameLoop.ProfTextStartFrame));
                Assert.That(endRecord.Type, Is.EqualTo(ProfLogType.GroupEnd));
                Assert.That(endRecord.GroupEnd.StartIndex, Is.EqualTo(startLog + 1));
            });
        }
        finally
        {
            dependencies.Clear();
        }
    }
}
