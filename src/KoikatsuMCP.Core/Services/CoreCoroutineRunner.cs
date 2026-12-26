using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using KoikatsuMCP.Contracts;
using UnityEngine;

namespace KoikatsuMCP.Core.Services
{
    internal sealed class CoreCoroutineHost : MonoBehaviour
    {
        internal event Action HostDestroyed;

        private void OnDestroy()
        {
            Action handler = HostDestroyed;
            if (handler != null)
            {
                try { handler(); } catch { }
            }
        }
    }

    /// <summary>
    /// Hot-reloadable coroutine runner enabling WaitForEndOfFrame() work marshaled cleanly
    /// back to synchronous HTTP request threads.
    /// </summary>
    public sealed class CoreCoroutineRunner
    {
        private sealed class PendingWait
        {
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            public readonly object StateLock = new object();
            public bool Completed;
            public bool CallerFinished;
            public object Result;
            public Exception Error;

            public void CompleteSuccess(object value)
            {
                lock (StateLock)
                {
                    if (Completed) return;
                    Result = value;
                    Completed = true;
                    if (!CallerFinished)
                    {
                        try { Done.Set(); } catch { }
                    }
                    else
                    {
                        try { Done.Close(); } catch { }
                    }
                }
            }

            public void CompleteError(Exception err)
            {
                lock (StateLock)
                {
                    if (Completed) return;
                    Error = err;
                    Completed = true;
                    if (!CallerFinished)
                    {
                        try { Done.Set(); } catch { }
                    }
                    else
                    {
                        try { Done.Close(); } catch { }
                    }
                }
            }

            public void MarkCallerFinished()
            {
                lock (StateLock)
                {
                    CallerFinished = true;
                    if (Completed)
                    {
                        try { Done.Close(); } catch { }
                    }
                }
            }
        }

        private readonly IMcpHost _host;
        private readonly object _waitsLock = new object();
        private readonly HashSet<PendingWait> _pendingWaits = new HashSet<PendingWait>();
        private volatile bool _disposed;
        private GameObject _go;
        private CoreCoroutineHost _behaviour;

        public CoreCoroutineRunner(IMcpHost host)
        {
            _host = host;
            _host.InvokeOnMainThread(EnsureHost, 10000);
        }

        private void EnsureHost()
        {
            if (_disposed) throw new ObjectDisposedException("CoreCoroutineRunner");
            if (_behaviour != null && _go != null) return;
            _go = new GameObject("KoikatsuMCP_CoroutineHost");
            UnityEngine.Object.DontDestroyOnLoad(_go);
            _behaviour = _go.AddComponent<CoreCoroutineHost>();
            _behaviour.HostDestroyed += OnHostDestroyed;
        }

        private void OnHostDestroyed()
        {
            CancelAllPending("Coroutine host GameObject was destroyed before coroutine completion.");
        }

        public T RunCoroutineSync<T>(Func<Action<T>, Action<Exception>, IEnumerator> routineFactory, int timeoutMs = 30000)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("CoreCoroutineRunner");
            }

            var wait = new PendingWait();
            lock (_waitsLock)
            {
                if (_disposed)
                {
                    wait.Done.Close();
                    throw new ObjectDisposedException("CoreCoroutineRunner");
                }
                _pendingWaits.Add(wait);
            }

            bool signaled = false;
            try
            {
                _host.InvokeOnMainThread(() =>
                {
                    EnsureHost();
                    IEnumerator routine = routineFactory(
                        val =>
                        {
                            RemovePending(wait);
                            wait.CompleteSuccess(val);
                        },
                        err =>
                        {
                            RemovePending(wait);
                            wait.CompleteError(err);
                        });
                    _behaviour.StartCoroutine(WrapCoroutine(routine, err =>
                    {
                        RemovePending(wait);
                        wait.CompleteError(err);
                    }));
                }, 10000);

                signaled = wait.Done.WaitOne(timeoutMs);
                if (!signaled)
                {
                    throw new TimeoutException("Timed out waiting for Unity coroutine completion (" + timeoutMs + "ms).");
                }

                Exception capturedError;
                object resultObj;
                lock (wait.StateLock)
                {
                    capturedError = wait.Error;
                    resultObj = wait.Result;
                }

                if (capturedError != null)
                {
                    throw new InvalidOperationException("Coroutine error: " + capturedError.Message, capturedError);
                }
                return resultObj != null ? (T)resultObj : default(T);
            }
            catch (Exception ex)
            {
                if (!signaled)
                {
                    wait.CompleteError(ex);
                }
                throw;
            }
            finally
            {
                RemovePending(wait);
                wait.MarkCallerFinished();
            }
        }

        private void RemovePending(PendingWait wait)
        {
            lock (_waitsLock)
            {
                _pendingWaits.Remove(wait);
            }
        }

        private void CancelAllPending(string reason)
        {
            List<PendingWait> snapshot;
            lock (_waitsLock)
            {
                if (_pendingWaits.Count == 0) return;
                snapshot = new List<PendingWait>(_pendingWaits);
                _pendingWaits.Clear();
            }

            var err = new ObjectDisposedException("CoreCoroutineRunner", reason);
            for (int i = 0; i < snapshot.Count; i++)
            {
                snapshot[i].CompleteError(err);
            }
        }

        private static IEnumerator WrapCoroutine(IEnumerator inner, Action<Exception> onError)
        {
            while (true)
            {
                object current;
                try
                {
                    if (!inner.MoveNext()) yield break;
                    current = inner.Current;
                }
                catch (Exception ex)
                {
                    onError(ex);
                    yield break;
                }
                yield return current;
            }
        }

        public void Dispose()
        {
            _disposed = true;
            CancelAllPending("CoreCoroutineRunner disposed.");
            try
            {
                _host.InvokeOnMainThread(() =>
                {
                    if (_behaviour != null)
                    {
                        _behaviour.HostDestroyed -= OnHostDestroyed;
                        _behaviour = null;
                    }
                    if (_go != null)
                    {
                        UnityEngine.Object.Destroy(_go);
                        _go = null;
                    }
                }, 5000);
            }
            catch { }
        }
    }
}
