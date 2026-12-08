using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Codebase;

internal static class PuckApi
{
    internal sealed class OfficialPlayerStats
    {
        internal PlayerTeam Team;
        internal int Goals;
        internal int Assists;
        internal int ShotsOnGoal;
        internal int Saves;
        internal int GoalsAgainst;
        internal int Blocks;
        internal int Passes;
        internal int ShotAttempts;
        internal int Hits;
        internal int Takeaways;
        internal int Giveaways;
        internal int FaceoffsWon;
        internal int FaceoffsLost;
        internal bool IsGoalie;
    }

    private sealed class EventSubscription
    {
        internal Type EventType;
        internal Action<object> Handler;
        internal Delegate Delegate;
    }

    private sealed class ExternalEventSubscription
    {
        internal EventInfo Event;
        internal Action<object> Handler;
        internal Delegate Delegate;
    }

    private static readonly object EventSubscriptionLock = new object();
    private static readonly List<EventSubscription> EventSubscriptions = new List<EventSubscription>();
    private static readonly object ExternalEventSubscriptionLock = new object();
    private static readonly List<ExternalEventSubscription> ExternalEventSubscriptions = new List<ExternalEventSubscription>();
    private static readonly Type PlayerRegistryType = typeof(Player).Assembly.GetType("PlayerRegistry");
    private static readonly Type PuckRegistryType = typeof(Puck).Assembly.GetType("PuckRegistry");
    private static readonly Type MatchStatisticsRegistryType = typeof(Player).Assembly.GetType("MatchStatisticsRegistry");
    private static readonly MethodInfo GetPlayersMethod = PlayerRegistryType?.GetMethod("GetPlayers", BindingFlags.Public | BindingFlags.Static);
    private static readonly MethodInfo GetPlayersByTeamMethod = PlayerRegistryType?.GetMethod("GetPlayersByTeam", BindingFlags.Public | BindingFlags.Static);
    private static readonly MethodInfo GetPlayerBySteamIdMethod = PlayerRegistryType?.GetMethod("GetPlayerBySteamId", BindingFlags.Public | BindingFlags.Static);
    private static readonly MethodInfo GetPlayerByClientIdMethod = PlayerRegistryType?.GetMethod("GetPlayerByClientId", BindingFlags.Public | BindingFlags.Static);
    private static readonly PropertyInfo LocalPlayerProperty = PlayerRegistryType?.GetProperty("LocalPlayer", BindingFlags.Public | BindingFlags.Static);
    private static readonly MethodInfo GetPuckMethod = PuckRegistryType?.GetMethod("GetPuck", BindingFlags.Public | BindingFlags.Static);
    private static readonly MethodInfo GetOfficialPlayerResultMethod = MatchStatisticsRegistryType?.GetMethod("GetPlayerResult", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(PlayerTeam) }, null);
    private static readonly MethodInfo GetOfficialPlayerResultsMethod = MatchStatisticsRegistryType?.GetMethod("GetPlayerResults", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
    private static readonly PropertyInfo OfficialPlayerResultsProperty = MatchStatisticsRegistryType?.GetProperty("PlayerResults", BindingFlags.Public | BindingFlags.Static);
    private static readonly FieldInfo ServerStateField = typeof(ServerManager).GetField("Server", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly MethodInfo EventSubscribeMethod = typeof(CurrentEventManager).GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(method => method.Name == "Subscribe" && method.IsGenericMethodDefinition && method.GetParameters().Length == 1);
    private static readonly MethodInfo EventUnsubscribeMethod = typeof(CurrentEventManager).GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(method => method.Name == "Unsubscribe" && method.IsGenericMethodDefinition && method.GetParameters().Length == 1);

    private static readonly Func<Player, string> SteamIdGetter = CreateGetter<string>("SteamId");
    private static readonly Func<Player, string> UsernameGetter = CreateGetter<string>("Username");
    private static readonly Func<Player, int> NumberGetter = CreateGetter<int>("Number");
    private static readonly Func<Player, int> GoalsGetter = CreateGetter<int>("Goals");
    private static readonly Func<Player, int> AssistsGetter = CreateGetter<int>("Assists");
    private static readonly Func<Player, int> ShotsOnGoalGetter = CreateGetter<int>("ShotsOnGoal");
    private static readonly Func<Player, int> SavesGetter = CreateGetter<int>("Saves");
    private static readonly Func<Player, int> GoalsAgainstGetter = CreateGetter<int>("GoalsAgainst");
    private static readonly Func<Player, ulong> PingGetter = CreateGetter<ulong>("Ping");

    internal static string SteamId(Player player) => player == null ? string.Empty : SteamIdGetter?.Invoke(player) ?? string.Empty;

    internal static string Username(Player player) => player == null ? string.Empty : UsernameGetter?.Invoke(player) ?? string.Empty;

    internal static int Number(Player player) => player == null ? 0 : NumberGetter != null ? NumberGetter(player) : 0;

    internal static int Goals(Player player) => player == null ? 0 : GoalsGetter != null ? GoalsGetter(player) : 0;

    internal static int Assists(Player player) => player == null ? 0 : AssistsGetter != null ? AssistsGetter(player) : 0;

    internal static int ShotsOnGoal(Player player) => player == null ? 0 : ShotsOnGoalGetter != null ? ShotsOnGoalGetter(player) : 0;

    internal static int Saves(Player player) => player == null ? 0 : SavesGetter != null ? SavesGetter(player) : 0;

    internal static int GoalsAgainst(Player player) => player == null ? 0 : GoalsAgainstGetter != null ? GoalsAgainstGetter(player) : 0;

    internal static ulong Ping(Player player) => player == null ? 0UL : PingGetter != null ? PingGetter(player) : 0UL;

    internal static List<Player> GetPlayers(bool includeReplay = false)
    {
        return InvokeList<Player>(GetPlayersMethod, includeReplay);
    }

    internal static List<Player> GetPlayersByTeam(PlayerTeam team, bool includeReplay = false)
    {
        return InvokeList<Player>(GetPlayersByTeamMethod, team, includeReplay);
    }

    internal static Player GetPlayerBySteamId(string steamId)
    {
        if (string.IsNullOrWhiteSpace(steamId) || GetPlayerBySteamIdMethod == null)
        {
            return null;
        }
        return GetPlayerBySteamIdMethod.Invoke(null, new object[] { steamId }) as Player;
    }

    internal static Player GetPlayerByClientId(ulong clientId)
    {
        if (GetPlayerByClientIdMethod == null)
        {
            return null;
        }
        return GetPlayerByClientIdMethod.Invoke(null, new object[] { clientId }) as Player;
    }

    internal static Player GetLocalPlayer()
    {
        try
        {
            return LocalPlayerProperty?.GetValue(null, null) as Player;
        }
        catch
        {
            return null;
        }
    }

    internal static OfficialPlayerStats GetOfficialPlayerStats(string steamId, PlayerTeam team)
    {
        if (string.IsNullOrWhiteSpace(steamId) || (GetOfficialPlayerResultMethod == null && GetOfficialPlayerResultsMethod == null))
        {
            return null;
        }
        try
        {
            object result = GetOfficialPlayerResultMethod?.Invoke(null, new object[] { steamId, team });
            if (result == null && GetOfficialPlayerResultsMethod != null)
            {
                if (GetOfficialPlayerResultsMethod.Invoke(null, new object[] { steamId }) is IEnumerable results)
                {
                    foreach (object candidate in results)
                    {
                        result = candidate;
                        break;
                    }
                }
            }
            if (result == null)
            {
                return null;
            }
            object skater = GetPropertyValue<object>(result, "skater");
            object goalie = GetPropertyValue<object>(result, "goalie");
            object role = skater ?? goalie;
            if (role == null)
            {
                return null;
            }
            return new OfficialPlayerStats
            {
                Team = GetPropertyValue(result, "team", team),
                Goals = GetCombinedRoleStatistic(skater, goalie, "goals"),
                Assists = GetCombinedRoleStatistic(skater, goalie, "primaryAssists") + GetCombinedRoleStatistic(skater, goalie, "secondaryAssists"),
                ShotsOnGoal = GetCombinedRoleStatistic(skater, goalie, "shotsOnGoal"),
                Saves = GetPropertyValue(goalie, "saves", 0),
                GoalsAgainst = GetPropertyValue(goalie, "goalsAgainst", 0),
                Blocks = GetPropertyValue(skater, "blockedShots", 0),
                Passes = GetCombinedRoleStatistic(skater, goalie, "passesCompleted"),
                ShotAttempts = GetCombinedRoleStatistic(skater, goalie, "shotAttempts"),
                Hits = GetCombinedRoleStatistic(skater, goalie, "hits"),
                Takeaways = GetCombinedRoleStatistic(skater, goalie, "takeaways"),
                Giveaways = GetCombinedRoleStatistic(skater, goalie, "giveaways"),
                FaceoffsWon = GetPropertyValue(skater, "faceoffsWon", 0),
                FaceoffsLost = GetPropertyValue(skater, "faceoffsLost", 0),
                IsGoalie = GetPropertyValue(goalie, "timeOnIce", 0f) > GetPropertyValue(skater, "timeOnIce", 0f)
                    || (GetPropertyValue(goalie, "saves", 0) + GetPropertyValue(goalie, "goalsAgainst", 0) > 0
                        && GetPropertyValue(skater, "timeOnIce", 0f) <= 0f)
            };
        }
        catch
        {
            return null;
        }
    }

    internal static List<string> GetOfficialPlayerSteamIds()
    {
        List<string> steamIds = new List<string>();
        if (OfficialPlayerResultsProperty == null)
        {
            return steamIds;
        }
        try
        {
            if (!(OfficialPlayerResultsProperty.GetValue(null, null) is IEnumerable results))
            {
                return steamIds;
            }
            foreach (object result in results)
            {
                string steamId = GetPropertyValue(result, "steamId", string.Empty);
                if (!string.IsNullOrWhiteSpace(steamId) && !steamIds.Contains(steamId))
                {
                    steamIds.Add(steamId);
                }
            }
        }
        catch
        {
        }
        return steamIds;
    }

    internal static Puck GetPuck(bool includeReplay = false)
    {
        return GetPuckMethod?.Invoke(null, new object[] { includeReplay }) as Puck;
    }

    internal static string GetServerName(ServerManager serverManager)
    {
        if (serverManager == null || ServerStateField == null)
        {
            return string.Empty;
        }
        try
        {
            object networkVariable = ServerStateField.GetValue(serverManager);
            object server = networkVariable?.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetValue(networkVariable, null);
            if (server == null)
            {
                return string.Empty;
            }
            FieldInfo nameField = server.GetType().GetField("Name", BindingFlags.Public | BindingFlags.Instance);
            return nameField?.GetValue(server)?.ToString() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    internal static bool Subscribe(string eventTypeName, Action<object> handler)
    {
        if (string.IsNullOrWhiteSpace(eventTypeName) || handler == null || EventSubscribeMethod == null)
        {
            return false;
        }
        Type eventType = typeof(Player).Assembly.GetType(eventTypeName);
        if (eventType == null)
        {
            return false;
        }
        try
        {
            Delegate eventDelegate = CreateEventDelegateMethod(eventType, handler);
            EventSubscribeMethod.MakeGenericMethod(eventType).Invoke(null, new object[] { eventDelegate });
            lock (EventSubscriptionLock)
            {
                EventSubscriptions.Add(new EventSubscription
                {
                    EventType = eventType,
                    Handler = handler,
                    Delegate = eventDelegate
                });
            }
            return true;
        }
        catch (Exception exception)
        {
            UnityEngine.Debug.LogWarning($"DomaStats could not subscribe to Puck event {eventTypeName}: {exception.Message}");
            return false;
        }
    }

    internal static bool Unsubscribe(string eventTypeName, Action<object> handler)
    {
        if (string.IsNullOrWhiteSpace(eventTypeName) || handler == null || EventUnsubscribeMethod == null)
        {
            return false;
        }
        Type eventType = typeof(Player).Assembly.GetType(eventTypeName);
        if (eventType == null)
        {
            return false;
        }
        EventSubscription subscription = null;
        lock (EventSubscriptionLock)
        {
            for (int index = EventSubscriptions.Count - 1; index >= 0; index--)
            {
                EventSubscription candidate = EventSubscriptions[index];
                if (candidate.EventType == eventType && candidate.Handler == handler)
                {
                    subscription = candidate;
                    EventSubscriptions.RemoveAt(index);
                    break;
                }
            }
        }
        if (subscription == null)
        {
            return false;
        }
        try
        {
            EventUnsubscribeMethod.MakeGenericMethod(eventType).Invoke(null, new object[] { subscription.Delegate });
            return true;
        }
        catch (Exception exception)
        {
            UnityEngine.Debug.LogWarning($"DomaStats could not unsubscribe from Puck event {eventTypeName}: {exception.Message}");
            return false;
        }
    }

    internal static bool SubscribeExternalEvent(string typeName, string eventName, Action<object> handler)
    {
        if (string.IsNullOrWhiteSpace(typeName) || string.IsNullOrWhiteSpace(eventName) || handler == null)
        {
            return false;
        }
        Type declaringType = FindLoadedType(typeName);
        if (declaringType == null)
        {
            return false;
        }
        EventInfo eventInfo;
        try
        {
            eventInfo = declaringType.GetEvent(eventName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        }
        catch
        {
            return false;
        }
        if (eventInfo == null || eventInfo.EventHandlerType == null || eventInfo.GetAddMethod(nonPublic: true) == null)
        {
            return false;
        }
        lock (ExternalEventSubscriptionLock)
        {
            if (ExternalEventSubscriptions.Any(subscription => subscription.Event == eventInfo && subscription.Handler == handler))
            {
                return true;
            }
        }
        try
        {
            Delegate eventDelegate = CreateExternalEventDelegateMethod(eventInfo.EventHandlerType, handler);
            if (eventDelegate == null)
            {
                return false;
            }
            eventInfo.GetAddMethod(nonPublic: true).Invoke(null, new object[] { eventDelegate });
            lock (ExternalEventSubscriptionLock)
            {
                ExternalEventSubscriptions.Add(new ExternalEventSubscription
                {
                    Event = eventInfo,
                    Handler = handler,
                    Delegate = eventDelegate
                });
            }
            return true;
        }
        catch (Exception exception)
        {
            UnityEngine.Debug.LogWarning($"DomaStats could not subscribe to external event {typeName}.{eventName}: {exception.Message}");
            return false;
        }
    }

    internal static bool UnsubscribeExternalEvent(string typeName, string eventName, Action<object> handler)
    {
        if (string.IsNullOrWhiteSpace(typeName) || string.IsNullOrWhiteSpace(eventName) || handler == null)
        {
            return false;
        }
        EventInfo eventInfo = null;
        Type declaringType = FindLoadedType(typeName);
        if (declaringType != null)
        {
            try
            {
                eventInfo = declaringType.GetEvent(eventName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            }
            catch
            {
            }
        }
        ExternalEventSubscription subscription = null;
        lock (ExternalEventSubscriptionLock)
        {
            for (int index = ExternalEventSubscriptions.Count - 1; index >= 0; index--)
            {
                ExternalEventSubscription candidate = ExternalEventSubscriptions[index];
                if ((candidate.Event == eventInfo || (eventInfo == null && candidate.Event?.Name == eventName && candidate.Event?.DeclaringType?.FullName == typeName)) && candidate.Handler == handler)
                {
                    subscription = candidate;
                    break;
                }
            }
        }
        if (subscription == null)
        {
            return false;
        }
        try
        {
            MethodInfo removeMethod = subscription.Event.GetRemoveMethod(nonPublic: true);
            if (removeMethod == null)
            {
                return false;
            }
            removeMethod.Invoke(null, new object[] { subscription.Delegate });
            lock (ExternalEventSubscriptionLock)
            {
                ExternalEventSubscriptions.Remove(subscription);
            }
            return true;
        }
        catch (Exception exception)
        {
            UnityEngine.Debug.LogWarning($"DomaStats could not unsubscribe from external event {typeName}.{eventName}: {exception.Message}");
            return false;
        }
    }

    internal static T EventProperty<T>(object message, string propertyName, T fallback = default(T))
    {
        if (message == null || string.IsNullOrWhiteSpace(propertyName))
        {
            return fallback;
        }
        try
        {
            PropertyInfo property = message.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            object value = property?.GetValue(message, null);
            return value is T typedValue ? typedValue : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static Func<Player, T> CreateGetter<T>(string propertyName)
    {
        try
        {
            MethodInfo getter = typeof(Player).GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance)?.GetGetMethod();
            return getter == null ? null : (Func<Player, T>)getter.CreateDelegate(typeof(Func<Player, T>));
        }
        catch
        {
            return null;
        }
    }

    private static T GetPropertyValue<T>(object instance, string propertyName, T fallback = default(T))
    {
        if (instance == null)
        {
            return fallback;
        }
        try
        {
            PropertyInfo property = instance.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            object value = property?.GetValue(instance, null);
            return value is T typedValue ? typedValue : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static int GetCombinedRoleStatistic(object skater, object goalie, string propertyName)
    {
        return GetPropertyValue(skater, propertyName, 0) + GetPropertyValue(goalie, propertyName, 0);
    }

    private static Delegate CreateEventDelegateMethod(Type eventType, Action<object> handler)
    {
        return typeof(PuckApi).GetMethod(nameof(CreateEventDelegate), BindingFlags.NonPublic | BindingFlags.Static).MakeGenericMethod(eventType).Invoke(null, new object[] { handler }) as Delegate;
    }

    private static Delegate CreateExternalEventDelegateMethod(Type eventHandlerType, Action<object> handler)
    {
        MethodInfo invokeMethod = eventHandlerType.GetMethod("Invoke", BindingFlags.Public | BindingFlags.Instance);
        ParameterInfo[] parameters = invokeMethod?.GetParameters();
        if (parameters == null || parameters.Length != 1 || invokeMethod.ReturnType != typeof(void) || parameters[0].ParameterType.IsByRef)
        {
            return null;
        }
        return typeof(PuckApi).GetMethod(nameof(CreateExternalEventDelegate), BindingFlags.NonPublic | BindingFlags.Static).MakeGenericMethod(parameters[0].ParameterType).Invoke(null, new object[] { handler, eventHandlerType }) as Delegate;
    }

    private static Delegate CreateExternalEventDelegate<T>(Action<object> handler, Type eventHandlerType)
    {
        Action<T> callback = value => handler(value);
        return Delegate.CreateDelegate(eventHandlerType, callback.Target, callback.Method);
    }

    private static Action<T> CreateEventDelegate<T>(Action<object> handler)
    {
        return value => handler(value);
    }

    private static Type FindLoadedType(string fullName)
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                Type type = assembly.GetType(fullName, throwOnError: false);
                if (type != null)
                {
                    return type;
                }
            }
            catch (ReflectionTypeLoadException)
            {
            }
            catch
            {
            }
        }
        return null;
    }

    private static List<T> InvokeList<T>(MethodInfo method, params object[] arguments)
    {
        if (method == null)
        {
            return new List<T>();
        }
        object result = method.Invoke(null, arguments);
        if (result is List<T> list)
        {
            return list;
        }
        return result is IEnumerable<T> enumerable ? enumerable.ToList() : new List<T>();
    }
}
