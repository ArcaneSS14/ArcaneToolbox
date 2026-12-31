using System.Net;
using Microsoft.Extensions.Primitives;
using Moq;
using NUnit.Framework;
using Robust.Server;
using Robust.Server.ServerStatus;
using Robust.Shared;
using Robust.Shared.Asynchronous;
using Robust.Shared.Configuration;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Timing;

namespace Robust.UnitTesting.Server.ServerStatus;

[TestFixture]
internal sealed class WatchdogValidationTest
{
    [TestCase("/update", null, HttpStatusCode.BadRequest, false)]
    [TestCase("/update", "wrong-test-token", HttpStatusCode.Unauthorized, false)]
    [TestCase("/shutdown", null, HttpStatusCode.BadRequest, false)]
    [TestCase("/shutdown", "wrong-test-token", HttpStatusCode.Unauthorized, false)]
    [TestCase("/update", "configured-test-token", HttpStatusCode.OK, true)]
    public async Task WatchdogRequestsRequireAuthWithoutLoggingIt(
        string path, string? auth, HttpStatusCode expected, bool restart)
    {
        var cfg = new Mock<IConfigurationManager>();
        cfg.Setup(c => c.GetCVar(CVars.WatchdogToken)).Returns("configured-test-token");
        cfg.Setup(c => c.GetCVar(CVars.WatchdogKey)).Returns(string.Empty);
        cfg.Setup(c => c.GetCVar(CVars.WatchdogBaseUrl)).Returns(string.Empty);
        var host = new Mock<IStatusHost>();
        var handlers = new List<StatusHostHandlerAsync>();
        host.Setup(h => h.AddHandler(It.IsAny<StatusHostHandlerAsync>()))
            .Callback<StatusHostHandlerAsync>(handler => handlers.Add(handler));
        var tasks = new Mock<ITaskManager>();
        tasks.Setup(t => t.RunOnMainThread(It.IsAny<Action>()))
            .Callback<Action>(callback => callback());
        var server = new Mock<IBaseServer>();
        var log = new SpyLogManager();
        var deps = IDependencyCollection.Create();
        deps.RegisterInstance<IStatusHost>(host.Object);
        deps.RegisterInstance<IConfigurationManager>(cfg.Object);
        deps.RegisterInstance<ITaskManager>(tasks.Object);
        deps.RegisterInstance<IBaseServer>(server.Object);
        deps.RegisterInstance<IGameTiming>(Mock.Of<IGameTiming>());
        deps.RegisterInstance<ILogManager>(log);
        deps.BuildGraph();

        var api = new WatchdogApi();
        deps.InjectDependencies(api);
        // PostInject uses the thread-local legacy Logger. Preserve this test thread's previous collection.
        var previous = IoCManager.Instance;
        IoCManager.InitThread(deps, replaceExisting: true);
        try
        {
            ((IPostInjectInit)api).PostInject();
        }
        finally
        {
            if (previous != null)
                IoCManager.InitThread(previous, replaceExisting: true);
            else
                IoCManager.Clear();
        }
        api.Initialize();
        var restartCount = 0;
        api.RestartRequested += _ => restartCount++;
        var context = new Mock<IStatusHandlerContext>();
        context.SetupGet(c => c.Url).Returns(new Uri("http://localhost" + path));
        context.SetupGet(c => c.RequestMethod).Returns(HttpMethod.Post);
        var headers = new Dictionary<string, StringValues>();
        if (auth != null)
            headers.Add("WatchdogToken", auth);
        context.SetupGet(c => c.RequestHeaders).Returns(headers);
        var responses = new List<HttpStatusCode>();
        context.Setup(c => c.RespondAsync(It.IsAny<string>(), It.IsAny<HttpStatusCode>(), It.IsAny<string>()))
            .Callback<string, HttpStatusCode, string>((_, code, _) => responses.Add(code))
            .Returns(Task.CompletedTask);
        context.Setup(c => c.RespondErrorAsync(It.IsAny<HttpStatusCode>()))
            .Callback<HttpStatusCode>(code => responses.Add(code))
            .Returns(Task.CompletedTask);

        var handled = false;
        foreach (var handler in handlers)
        {
            if (!await handler(context.Object))
                continue;
            handled = true;
            break;
        }

        Assert.That(handled, Is.True);
        Assert.That(responses, Is.EqualTo(new[] { expected }));
        Assert.That(restartCount, Is.EqualTo(restart ? 1 : 0));
        server.Verify(s => s.Shutdown(It.IsAny<string>()), Times.Never);
        var verboseLogs = string.Join("\n", ((SpyLogger)log.RootSawmill).VerboseMessages);
        Assert.That(verboseLogs, Does.Not.Contain("configured-test-token"));
        Assert.That(verboseLogs, Does.Not.Contain("wrong-test-token"));
    }
}
