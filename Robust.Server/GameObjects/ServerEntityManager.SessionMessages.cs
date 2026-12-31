using System;
using System.Collections.Generic;
using System.Reflection;
using Robust.Shared.GameObjects;

namespace Robust.Server.GameObjects
{
    public sealed partial class ServerEntityManager
    {
        private static readonly MethodInfo CreateSessionMessageMethod =
            typeof(ServerEntityManager).GetMethod(nameof(CreateSessionMessageOf), BindingFlags.NonPublic | BindingFlags.Static)!;

        // DispatchEntityNetworkMessage runs on the server tick thread.
        private readonly Dictionary<Type, Func<EntitySessionEventArgs, EntityEventArgs, object>> _sessionMessageFactories = new();

        private object CreateSessionMessage(EntitySessionEventArgs args, EntityEventArgs message)
        {
            var type = message.GetType();
            if (!_sessionMessageFactories.TryGetValue(type, out var factory))
            {
                factory = CreateSessionMessageMethod.MakeGenericMethod(type)
                    .CreateDelegate<Func<EntitySessionEventArgs, EntityEventArgs, object>>();
                _sessionMessageFactories.Add(type, factory);
            }

            return factory(args, message);
        }

        private static object CreateSessionMessageOf<T>(EntitySessionEventArgs args, EntityEventArgs message)
            where T : EntityEventArgs
        {
            return new EntitySessionMessage<T>(args, (T) message);
        }
    }
}
