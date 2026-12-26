using System;
using System.Collections.Generic;
using System.Threading;

namespace KoikatsuMCP.Loader
{
    internal sealed class MainThreadDispatcher
    {
        private sealed class WorkItem
        {
            public readonly Action Action;
            public readonly ManualResetEvent DoneEvent;
            public readonly object StateLock = new object();
            public volatile bool Cancelled;
            public bool Completed;
            public bool CallerFinished;
            public Exception Error;

            public WorkItem(Action action)
            {
                Action = action;
                DoneEvent = new ManualResetEvent(false);
            }

            public void TryCloseLocked()
            {
                if (Completed && CallerFinished)
                {
                    try { DoneEvent.Close(); } catch { }
                }
            }
        }

        private readonly object _lock = new object();
        private readonly Queue<WorkItem> _queue = new Queue<WorkItem>();
        private readonly int _mainThreadId;
        private volatile bool _disposed;

        public MainThreadDispatcher(int mainThreadId)
        {
            _mainThreadId = mainThreadId;
        }

        public bool IsMainThread
        {
            get { return Thread.CurrentThread.ManagedThreadId == _mainThreadId; }
        }

        public T Invoke<T>(Func<T> func, int timeoutMs)
        {
            if (func == null) throw new ArgumentNullException("func");
            if (IsMainThread)
            {
                return func();
            }

            T result = default(T);
            Invoke((Action)delegate { result = func(); }, timeoutMs);
            return result;
        }

        public void Invoke(Action action, int timeoutMs)
        {
            if (action == null) throw new ArgumentNullException("action");
            if (IsMainThread)
            {
                action();
                return;
            }
            if (_disposed)
            {
                throw new ObjectDisposedException("MainThreadDispatcher");
            }

            var item = new WorkItem(action);
            lock (_lock)
            {
                if (_disposed)
                {
                    item.DoneEvent.Close();
                    throw new ObjectDisposedException("MainThreadDispatcher");
                }
                _queue.Enqueue(item);
            }

            int waitMs = timeoutMs > 0 ? timeoutMs : 15000;
            bool signaled = false;
            Exception errorSnapshot = null;

            try
            {
                signaled = item.DoneEvent.WaitOne(waitMs);
            }
            finally
            {
                lock (item.StateLock)
                {
                    if (!signaled)
                    {
                        item.Cancelled = true;
                    }
                    errorSnapshot = item.Error;
                    item.CallerFinished = true;
                    item.TryCloseLocked();
                }
            }

            if (!signaled)
            {
                throw new TimeoutException("Timed out waiting for Unity main thread execution (" + waitMs + "ms).");
            }
            if (errorSnapshot != null)
            {
                throw new InvalidOperationException("Main thread execution error: " + errorSnapshot.Message, errorSnapshot);
            }
        }

        public void ProcessQueue(int maxItemsPerFrame)
        {
            int processed = 0;
            while (processed < maxItemsPerFrame)
            {
                WorkItem item = null;
                lock (_lock)
                {
                    if (_queue.Count > 0)
                    {
                        item = _queue.Dequeue();
                    }
                }
                if (item == null) break;

                bool skip = false;
                lock (item.StateLock)
                {
                    if (item.Cancelled)
                    {
                        skip = true;
                        item.Completed = true;
                        item.TryCloseLocked();
                    }
                }

                if (skip)
                {
                    processed++;
                    continue;
                }

                Exception caught = null;
                try
                {
                    item.Action();
                }
                catch (Exception ex)
                {
                    caught = ex;
                }

                lock (item.StateLock)
                {
                    item.Error = caught;
                    item.Completed = true;
                    if (!item.CallerFinished)
                    {
                        try { item.DoneEvent.Set(); } catch { }
                    }
                    else
                    {
                        item.TryCloseLocked();
                    }
                }
                processed++;
            }
        }

        public void Dispose()
        {
            _disposed = true;
            var drained = new List<WorkItem>();
            lock (_lock)
            {
                while (_queue.Count > 0)
                {
                    drained.Add(_queue.Dequeue());
                }
            }

            foreach (WorkItem item in drained)
            {
                lock (item.StateLock)
                {
                    if (item.Completed) continue;
                    item.Error = new ObjectDisposedException("MainThreadDispatcher");
                    item.Completed = true;
                    if (!item.CallerFinished)
                    {
                        try { item.DoneEvent.Set(); } catch { }
                    }
                    else
                    {
                        item.TryCloseLocked();
                    }
                }
            }
        }
    }
}
