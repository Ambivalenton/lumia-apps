using System;
using System.IO;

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

    /// <summary>Turns modern JavaScript into the dialect Internet Explorer 11 understands.</summary>
    public interface IScriptCompiler
    {
        /// <summary>Returns the compiled script, or null when it could not be translated.</summary>
        string Compile(string source, bool module);
    }
}
