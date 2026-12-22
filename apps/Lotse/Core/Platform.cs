using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Lotse.Core
{
    /// <summary>What the shared code needs from the device. All calls may block and run off the UI thread.</summary>
    public interface IPlatform
    {
        /// <summary>Opens a plain TCP connection.</summary>
        Stream Connect(string host, int port);
        byte[] RandomBytes(int count);
        /// <summary>Returns null when the file does not exist.</summary>
        byte[] ReadFile(string name);
        void WriteFile(string name, byte[] data);
        void DeleteFile(string name);
        /// <summary>Reads a file shipped with the app.</summary>
        byte[] ReadAsset(string name);
        void Log(string message);
    }

    /// <summary>
    /// Network work blocks its thread. The phone's thread pool has only a few and grows slowly, so each such job gets a
    /// thread of its own.
    /// </summary>
    public static class Background
    {
        public static Task<T> Run<T>(Func<T> work)
        {
            return Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    /// <summary>Turns modern JavaScript into the dialect Internet Explorer 11 understands.</summary>
    public interface IScriptCompiler
    {
        /// <summary>Returns the compiled script, or null when it could not be translated.</summary>
        string Compile(string source, bool module);
    }
}
