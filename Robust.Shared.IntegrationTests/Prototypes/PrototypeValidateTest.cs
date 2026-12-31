using NUnit.Framework;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Server;

namespace Robust.Shared.IntegrationTests.Prototypes;

[TestFixture]
[TestOf(typeof(IPrototypeManager))]
internal sealed partial class PrototypeValidateTest
{
    private const string Prototypes = """
- type: entity
  id: PrototypeValidateTestValid
  components:
  - type: PrototypeValidateTestRequired
    value: 1

- type: entity
  id: PrototypeValidateTestMissing
  components:
  - type: PrototypeValidateTestRequired

- type: entity
  id: PrototypeValidateTestAbstractMissing
  abstract: true
  components:
  - type: PrototypeValidateTestRequired

- type: entity
  id: PrototypeValidateTestInherited
  parent: PrototypeValidateTestValid
""";

    [Test]
    public void ValidationUsesTheCallingWorld()
    {
        const string id = "PrototypeValidateTestWorldLocal";
        var hasMapping = RobustServerSimulation.NewSimulation()
            .RegisterPrototypes(prototypes => prototypes.LoadString($"- type: entity\n  id: {id}\n  abstract: true"))
            .InitializeInstance();
        var empty = RobustServerSimulation.NewSimulation().InitializeInstance();
        var node = new ValueDataNode(id);

        Assert.That(ProtoIdSerializer<EntityPrototype>.Validate(hasMapping.Collection, node).Valid, Is.True);
        Assert.That(ProtoIdSerializer<EntityPrototype>.Validate(empty.Collection, node).Valid, Is.False);
        Assert.That(ProtoIdSerializer<EntityPrototype>.Validate(hasMapping.Collection, node).Valid, Is.True);
    }

    /// <summary>
    /// Makes sure prototype validation actually does its job like if required datafields aren't being set.
    /// </summary>
    [Test]
    public void TestReadFailureReported()
    {
        var sim = RobustServerSimulation.NewSimulation()
            .RegisterReflection(factory => factory.LoadAssemblies(typeof(PrototypeValidateTest).Assembly))
            .RegisterComponents(factory => factory.RegisterClass<PrototypeValidateTestRequiredComponent>())
            .AddRoot(factory =>
            {
                var root = new MemoryContentRoot();
                root.AddOrUpdateFile(new ResPath("/ValidateTest/prototypes.yml"), Prototypes);
                factory.AddRoot(new ResPath("/"), root);
            })
            .RegisterDependencies(factory => factory.Register<ILogManager, SpyLogManager>(true))
            .ChangeCVar(factory => factory.SetCVar(RTCVars.FailureLogLevel, LogLevel.Fatal))
            .RegisterPrototypes(factory => factory.LoadDirectory(new ResPath("/ValidateTest")))
            .InitializeInstance();

        var errors = sim.Resolve<IPrototypeManager>().ValidateDirectory(new ResPath("/ValidateTest"));
        var messages = errors.Values.SelectMany(x => x).Select(x => x.ErrorReason).ToList();

        Assert.That(messages, Has.Count.EqualTo(1), string.Join("\n", messages));
        Assert.That(messages[0], Does.Contain("PrototypeValidateTestMissing"));
    }
}

public sealed partial class PrototypeValidateTestRequiredComponent : Component
{
    [DataField(required: true)]
    public int Value;
}
