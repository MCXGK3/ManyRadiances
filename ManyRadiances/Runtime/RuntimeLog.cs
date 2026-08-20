using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace ManyRadiances.Runtime
{
    public sealed class RuntimeLog : IDisposable
    {
        private const int MaxExternalMessageKeys = 128;
        private const int MaxInternalMessageKeys = 256;
        private static readonly TimeSpan ExternalRepeatWindow = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan InternalRepeatWindow = TimeSpan.FromSeconds(10);

        private readonly Action<string> _info;
        private readonly Action<string> _warning;
        private readonly Action<string> _error;
        private readonly Queue<string> _recent = new Queue<string>();
        private readonly Dictionary<string, ExternalRepeatState> _externalRepeats =
            new Dictionary<string, ExternalRepeatState>(StringComparer.Ordinal);
        private readonly Dictionary<string, InternalRepeatState> _internalRepeats =
            new Dictionary<string, InternalRepeatState>(StringComparer.Ordinal);
        private readonly HashSet<string> _onceKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly object _gate = new object();
        private StreamWriter _sessionWriter;
        private bool _disposed;

        public RuntimeLog(
            Action<string> info,
            Action<string> warning,
            Action<string> error,
            string diagnosticRoot = null)
        {
            _info = info ?? (_ => { });
            _warning = warning ?? _info;
            _error = error ?? _warning;
            if (!string.IsNullOrWhiteSpace(diagnosticRoot))
            {
                TryOpenSessionLog(diagnosticRoot);
            }
        }

        public IReadOnlyCollection<string> Recent => _recent;
        public string SessionLogPath { get; private set; }
        public ModuleLog ForModule(string moduleId) => new ModuleLog(this, moduleId);

        public void Info(string message) => Write("INFO", message, _info);
        public void Warn(string message) => Write("WARN", message, _warning);
        public void Error(string message) => Write("ERROR", message, _error);

        public void InfoOnce(string key, string message)
        {
            lock (_gate)
            {
                if (_disposed || !_onceKeys.Add(key ?? message ?? string.Empty)) return;
            }
            Info(message);
        }

        public void WarnLimited(string key, string message) =>
            WriteLimited("WARN", key, message, _warning);

        public void ErrorLimited(string key, Exception exception, string operation)
        {
            string message = $"{operation} failed: {exception}";
            WriteLimited("ERROR", key, message, _error);
        }

        public void CaptureExternal(string source, string message, string stackTrace = null)
        {
            string normalizedSource = string.IsNullOrWhiteSpace(source) ? "UNKNOWN" : source.Trim();
            string preview = FirstLine(message);
            string key = normalizedSource + "\n" + preview;
            string combined = string.IsNullOrWhiteSpace(stackTrace)
                ? message
                : message + Environment.NewLine + stackTrace;
            DateTime now = DateTime.UtcNow;

            lock (_gate)
            {
                if (_disposed) return;
                if (_externalRepeats.TryGetValue(key, out ExternalRepeatState existing))
                {
                    if (now - existing.LastSeenUtc <= ExternalRepeatWindow)
                    {
                        existing.SuppressedCount++;
                        existing.LastSeenUtc = now;
                        return;
                    }

                    WriteExternalSummary(existing);
                    existing.Reset(now);
                }
                else
                {
                    if (_externalRepeats.Count >= MaxExternalMessageKeys)
                    {
                        ExternalRepeatState oldest = _externalRepeats.Values
                            .OrderBy(state => state.LastSeenUtc)
                            .First();
                        WriteExternalSummary(oldest);
                        _externalRepeats.Remove(oldest.Key);
                    }
                    _externalRepeats.Add(key, new ExternalRepeatState(key, normalizedSource, preview, now));
                }

                WriteFileLine("EXTERNAL/" + normalizedSource, combined);
            }
        }

        public void Flush()
        {
            lock (_gate)
            {
                FlushExternalSummaries();
                FlushInternalSummaries();
                try { _sessionWriter?.Flush(); }
                catch (Exception) { }
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                try
                {
                    FlushExternalSummaries();
                    FlushInternalSummaries();
                    WriteFileLine("SESSION", "Session log closed");
                    _sessionWriter?.Flush();
                    _sessionWriter?.Dispose();
                }
                catch (Exception) { }
                _sessionWriter = null;
                _disposed = true;
            }
        }

        private void Write(string level, string message, Action<string> sink)
        {
            string line = $"[Runtime/{level}] {message}";
            lock (_gate)
            {
                _recent.Enqueue(line);
                while (_recent.Count > 200)
                {
                    _recent.Dequeue();
                }
                WriteFileLine(level, message);
            }

            sink(line);
        }

        private void WriteLimited(string level, string key, string message, Action<string> sink)
        {
            string normalizedKey = level + ":" + (key ?? FirstLine(message));
            string summary = null;
            bool emit = true;
            DateTime now = DateTime.UtcNow;
            lock (_gate)
            {
                if (_disposed) return;
                if (_internalRepeats.TryGetValue(normalizedKey, out InternalRepeatState state))
                {
                    if (now - state.LastSeenUtc <= InternalRepeatWindow)
                    {
                        state.SuppressedCount++;
                        state.LastSeenUtc = now;
                        emit = false;
                    }
                    else
                    {
                        summary = state.FormatSummary();
                        state.Reset(now, FirstLine(message));
                    }
                }
                else
                {
                    if (_internalRepeats.Count >= MaxInternalMessageKeys)
                    {
                        InternalRepeatState oldest = _internalRepeats.Values
                            .OrderBy(value => value.LastSeenUtc).First();
                        summary = oldest.FormatSummary();
                        _internalRepeats.Remove(oldest.Key);
                    }
                    _internalRepeats[normalizedKey] =
                        new InternalRepeatState(normalizedKey, level, FirstLine(message), now);
                }
            }
            if (!string.IsNullOrEmpty(summary)) Write(level, summary, sink);
            if (emit) Write(level, message, sink);
        }

        private void TryOpenSessionLog(string diagnosticRoot)
        {
            try
            {
                DateTime now = DateTime.Now;
                string dailyDirectory = Path.Combine(
                    Path.GetFullPath(diagnosticRoot),
                    "Logs",
                    now.ToString("yyyy-MM-dd"));
                Directory.CreateDirectory(dailyDirectory);
                string baseName = $"ManyRadiances-{now:yyyyMMdd-HHmmss-fff}-p{Process.GetCurrentProcess().Id}";
                string path = Path.Combine(dailyDirectory, baseName + ".log");
                int suffix = 2;
                while (File.Exists(path))
                {
                    path = Path.Combine(dailyDirectory, baseName + "-" + suffix++ + ".log");
                }

                _sessionWriter = new StreamWriter(path, false, new UTF8Encoding(false))
                {
                    AutoFlush = true
                };
                SessionLogPath = path;
                WriteFileLine("SESSION", $"Started local={now:O}; utc={DateTime.UtcNow:O}; pid={Process.GetCurrentProcess().Id}");
                WriteFileLine("SESSION", $"CLR={Environment.Version}; OS={Environment.OSVersion}; 64bit={Environment.Is64BitProcess}");
            }
            catch (Exception exception)
            {
                SessionLogPath = null;
                _sessionWriter = null;
                try { _warning($"[Runtime/WARN] Could not create independent session log: {exception}"); }
                catch (Exception) { }
            }
        }

        private void FlushExternalSummaries()
        {
            foreach (ExternalRepeatState state in _externalRepeats.Values)
            {
                WriteExternalSummary(state);
                state.Reset(state.LastSeenUtc);
            }
        }

        private void FlushInternalSummaries()
        {
            foreach (InternalRepeatState state in _internalRepeats.Values)
            {
                string summary = state.FormatSummary();
                if (!string.IsNullOrEmpty(summary))
                    WriteFileLine(state.Level + "/SUMMARY", summary);
                state.Reset(state.LastSeenUtc, state.Preview);
            }
        }

        private void WriteExternalSummary(ExternalRepeatState state)
        {
            if (state == null || state.SuppressedCount < 1) return;
            double seconds = Math.Max(0, (state.LastSeenUtc - state.FirstSeenUtc).TotalSeconds);
            WriteFileLine("EXTERNAL/" + state.Source + "/SUMMARY",
                $"Suppressed {state.SuppressedCount} repeated message(s) over {seconds:F1}s: {state.Preview}");
        }

        private static string FirstLine(string message)
        {
            string value = message ?? string.Empty;
            int end = value.IndexOfAny(new[] { '\r', '\n' });
            if (end >= 0) value = value.Substring(0, end);
            value = value.Trim();
            if (value.Length > 512) value = value.Substring(0, 512);
            return value;
        }

        private void WriteFileLine(string level, string message)
        {
            if (_sessionWriter == null || _disposed) return;
            try
            {
                string normalized = (message ?? string.Empty)
                    .Replace("\r\n", "\n")
                    .Replace('\r', '\n')
                    .Replace("\n", Environment.NewLine + "    ");
                _sessionWriter.WriteLine(
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [T{Thread.CurrentThread.ManagedThreadId}] {normalized}");
            }
            catch (Exception)
            {
                try { _sessionWriter?.Dispose(); }
                catch (Exception) { }
                _sessionWriter = null;
            }
        }

        private sealed class ExternalRepeatState
        {
            public ExternalRepeatState(string key, string source, string preview, DateTime now)
            {
                Key = key;
                Source = source;
                Preview = preview;
                Reset(now);
            }

            public string Key { get; }
            public string Source { get; }
            public string Preview { get; }
            public DateTime FirstSeenUtc { get; private set; }
            public DateTime LastSeenUtc { get; set; }
            public int SuppressedCount { get; set; }

            public void Reset(DateTime now)
            {
                FirstSeenUtc = now;
                LastSeenUtc = now;
                SuppressedCount = 0;
            }
        }

        private sealed class InternalRepeatState
        {
            internal InternalRepeatState(string key, string level, string preview, DateTime now)
            {
                Key = key;
                Level = level;
                Reset(now, preview);
            }

            internal string Key { get; }
            internal string Level { get; }
            internal string Preview { get; private set; }
            internal DateTime FirstSeenUtc { get; private set; }
            internal DateTime LastSeenUtc { get; set; }
            internal int SuppressedCount { get; set; }

            internal void Reset(DateTime now, string preview)
            {
                Preview = preview;
                FirstSeenUtc = now;
                LastSeenUtc = now;
                SuppressedCount = 0;
            }

            internal string FormatSummary()
            {
                if (SuppressedCount < 1) return null;
                double seconds = Math.Max(0, (LastSeenUtc - FirstSeenUtc).TotalSeconds);
                return $"Suppressed {SuppressedCount} repeated internal message(s) over {seconds:F1}s: {Preview}";
            }
        }
    }

    public sealed class ModuleLog
    {
        private readonly RuntimeLog _owner;
        private readonly string _prefix;
        private readonly string _keyPrefix;

        internal ModuleLog(RuntimeLog owner, string moduleId)
        {
            _owner = owner;
            _prefix = $"[Module:{moduleId}] ";
            _keyPrefix = (moduleId ?? "unknown") + ":";
        }

        public void Info(string message) => _owner.Info(_prefix + message);
        public void Warn(string message) => _owner.Warn(_prefix + message);
        public void Error(string message) => _owner.Error(_prefix + message);
        public void InfoOnce(string key, string message) =>
            _owner.InfoOnce(_keyPrefix + key, _prefix + message);
        public void WarnLimited(string key, string message) =>
            _owner.WarnLimited(_keyPrefix + key, _prefix + message);
        public void ErrorLimited(string key, Exception exception, string operation) =>
            _owner.ErrorLimited(_keyPrefix + key, exception, _prefix + operation);
        public void Error(Exception exception, string operation) =>
            Error($"{operation} failed: {exception}");
    }
}
