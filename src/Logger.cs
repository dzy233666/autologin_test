using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WxxyClient
{
    public class Logger
    {
        private readonly object _lock = new object();
        private readonly string _path;
        private readonly List<string> _lines = new List<string>();
        private long _version = 0;
        private const int MaxLines = 600;
        private const long MaxBytes = 1024 * 1024;

        public Logger(string path)
        {
            _path = path;
            LoadTail();
        }

        public string Path { get { return _path; } }

        public long Version
        {
            get { lock (_lock) { return _version; } }
        }

        public void Write(string tag, string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + tag + "] " + message;
            lock (_lock)
            {
                try
                {
                    RotateIfNeeded();
                    File.AppendAllText(_path, line + "\r\n", new UTF8Encoding(false));
                }
                catch { }
                _lines.Add(line);
                if (_lines.Count > MaxLines) _lines.RemoveRange(0, _lines.Count - MaxLines);
                _version++;
            }
        }

        public string[] Tail(int count)
        {
            lock (_lock)
            {
                if (count < 1) count = 1;
                int start = _lines.Count - count;
                if (start < 0) start = 0;
                return _lines.GetRange(start, _lines.Count - start).ToArray();
            }
        }

        private void LoadTail()
        {
            try
            {
                if (!File.Exists(_path)) return;
                FileInfo fi = new FileInfo(_path);
                if (fi.Length > MaxBytes) return;
                string[] all = File.ReadAllLines(_path, Encoding.UTF8);
                int start = all.Length - 200;
                if (start < 0) start = 0;
                for (int i = start; i < all.Length; i++)
                {
                    if (!string.IsNullOrEmpty(all[i])) _lines.Add(all[i]);
                }
            }
            catch { }
        }

        private void RotateIfNeeded()
        {
            try
            {
                if (!File.Exists(_path)) return;
                FileInfo fi = new FileInfo(_path);
                if (fi.Length < MaxBytes) return;
                string old = _path + ".1";
                if (File.Exists(old)) File.Delete(old);
                File.Move(_path, old);
            }
            catch { }
        }
    }
}
