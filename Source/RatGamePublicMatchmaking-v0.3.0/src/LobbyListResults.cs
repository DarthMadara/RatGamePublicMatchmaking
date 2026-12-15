using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace RatGamePublicMatchmaking
{
    // Facepunch's public LobbyQuery wrapper discards this distinction. Read its
    // original CallResult instead: nullable callback absent = failure, count 0 = success.
    // No Steam API is replaced and no global callback or Harmony patch is installed.
    internal static class LobbyListResults
    {
        internal static Task<T[]> Read<T>(object call, Func<int, T> readLobby, int maximum, string kind)
        {
            var completed = new TaskCompletionSource<T[]>();
            int consumed = 0;
            try
            {
                var type = call.GetType();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var ready = type.GetProperty("IsCompleted", flags);
                var onCompleted = type.GetMethod("OnCompleted", flags, null, new[] { typeof(Action) }, null);
                var getResult = type.GetMethod("GetResult", flags, null, Type.EmptyTypes, null);
                var resultType = getResult == null ? null : Nullable.GetUnderlyingType(getResult.ReturnType);
                var countField = resultType?.GetField("LobbiesMatching", flags);
                if (ready?.PropertyType != typeof(bool) || onCompleted?.ReturnType != typeof(void) ||
                    countField?.FieldType != typeof(uint) || maximum <= 0)
                    throw new InvalidOperationException("Steam lobby-list callback contract is unsupported.");

                void Finish()
                {
                    if (Interlocked.Exchange(ref consumed, 1) != 0) return;
                    try
                    {
                        // Reflection boxes a populated Nullable<T> as T and an
                        // absent Nullable<T> as null. Do not coalesce that null.
                        object? result = getResult!.Invoke(call, null);
                        if (result == null)
                            throw new InvalidOperationException("Steam " + kind + " discovery failed: no successful call result.");
                        uint count = (uint)countField!.GetValue(result)!;
                        if (count > maximum)
                            throw new InvalidOperationException("Steam " + kind + " discovery returned an invalid result count.");
                        var lobbies = new T[(int)count];
                        // Read the per-search index table before completing the task
                        // and allowing the next request to replace Steam's list.
                        for (int i = 0; i < lobbies.Length; i++) lobbies[i] = readLobby(i);
                        completed.TrySetResult(lobbies);
                    }
                    catch (Exception error) { completed.TrySetException(Unwrap(error)); }
                }

                if ((bool)ready!.GetValue(call)!) Finish();
                else onCompleted!.Invoke(call, new object[] { (Action)Finish });
            }
            catch (Exception error) { completed.TrySetException(Unwrap(error)); }
            return completed.Task;
        }

        private static Exception Unwrap(Exception error) =>
            error is TargetInvocationException invocation && invocation.InnerException != null ? invocation.InnerException : error;
    }
}
