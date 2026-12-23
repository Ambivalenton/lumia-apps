using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Suchtaste
{
    /// <summary>Registry and files through kernelbase.dll. WinRT has no API for either outside the app's own folder.</summary>
    static class Native
    {
        const string Dll = "kernelbase.dll";
        const int NotFound = 2, PathNotFound = 3, NoMoreFiles = 18, AlreadyExists = 183, NotEmpty = 145, NotAFolder = 267;
        const uint KeyRead = 0x20019, KeyWrite = 0x20006;
        static readonly IntPtr Invalid = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FindData
        {
            public uint Attributes;
            public uint Created0, Created1, Accessed0, Accessed1, Written0, Written1;
            public uint SizeHigh, SizeLow, Reserved0, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
        }

        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int RegOpenKeyExW(IntPtr root, string path, uint options, uint access, out IntPtr key);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int RegCreateKeyExW(IntPtr root, string path, uint reserved, string type, uint options, uint access, IntPtr security, out IntPtr key, out uint disposition);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int RegQueryValueExW(IntPtr key, string name, IntPtr reserved, out uint type, byte[] data, ref uint size);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int RegSetValueExW(IntPtr key, string name, uint reserved, uint type, byte[] data, uint size);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int RegDeleteValueW(IntPtr key, string name);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int RegDeleteTreeW(IntPtr key, string path);
        [DllImport(Dll)] static extern int RegCloseKey(IntPtr key);
        [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
        [DllImport(Dll, SetLastError = true)] static extern bool ReadFile(IntPtr file, byte[] data, uint count, out uint done, IntPtr overlapped);
        [DllImport(Dll, SetLastError = true)] static extern bool WriteFile(IntPtr file, byte[] data, uint count, out uint done, IntPtr overlapped);
        [DllImport(Dll, SetLastError = true)] static extern bool GetFileSizeEx(IntPtr file, out long size);
        [DllImport(Dll, SetLastError = true)] static extern bool CloseHandle(IntPtr handle);
        [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)] static extern bool DeleteFileW(string path);
        [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateDirectoryW(string path, IntPtr security);
        [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)] static extern bool RemoveDirectoryW(string path);
        [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFileExW(string pattern, int level, out FindData data, int search, IntPtr filter, uint flags);
        [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)] static extern bool FindNextFileW(IntPtr find, out FindData data);
        [DllImport(Dll, SetLastError = true)] static extern bool FindClose(IntPtr find);
        [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetFileSecurityW(string path, uint what, byte[] descriptor, uint size, out uint needed);
        [DllImport("sechost.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ConvertSecurityDescriptorToStringSecurityDescriptorW(byte[] descriptor, uint revision, uint what, out IntPtr text, out uint length);
        [DllImport(Dll)] static extern IntPtr LocalFree(IntPtr memory);

        static Exception Error(int code, string what)
        {
            string reason = code == 5 ? "Zugriff verweigert, " : code == NotFound || code == PathNotFound ? "nicht gefunden, " : "";
            return new Exception(what + ": " + reason + "Fehler " + code);
        }
        static Exception Error(string what) { return Error(Marshal.GetLastWin32Error(), what); }

        /// <summary>One registry key. A missing key reads as empty and is created by the first write.</summary>
        public sealed class Key
        {
            public static readonly IntPtr User = new IntPtr(unchecked((int)0x80000001)), Machine = new IntPtr(unchecked((int)0x80000002));
            readonly IntPtr root;
            readonly string path;
            public Key(IntPtr root, string path) { this.root = root; this.path = path; }
            public override string ToString() { return (root == User ? "HKCU\\" : "HKLM\\") + path; }

            /// <summary>Asks for the right to write without writing anything. Null means yes. For a missing key the one above it counts.</summary>
            public string WriteError()
            {
                IntPtr key;
                int code = RegOpenKeyExW(root, path, 0, KeyRead | KeyWrite, out key);
                int parent = path.LastIndexOf('\\');
                if (code == NotFound && parent > 0) return new Key(root, path.Substring(0, parent)).WriteError();
                if (code != 0) return Error(code, ToString()).Message;
                RegCloseKey(key);
                return null;
            }

            /// <summary>The value and its type, or null if the value or the key does not exist.</summary>
            public Value Read(string name)
            {
                IntPtr key;
                int code = RegOpenKeyExW(root, path, 0, KeyRead, out key);
                if (code == NotFound) return null;
                if (code != 0) throw Error(code, "Lesen von " + this);
                try
                {
                    uint type, size = 0;
                    code = RegQueryValueExW(key, name, IntPtr.Zero, out type, null, ref size);
                    if (code == NotFound) return null;
                    var data = new byte[size];
                    if (code == 0 && size > 0) code = RegQueryValueExW(key, name, IntPtr.Zero, out type, data, ref size);
                    if (code != 0) throw Error(code, "Lesen von " + this + "\\" + name);
                    return new Value { Type = type, Data = data };
                }
                finally { RegCloseKey(key); }
            }

            public void Write(string name, Value value)
            {
                IntPtr key;
                uint disposition;
                int code = RegCreateKeyExW(root, path, 0, null, 0, KeyRead | KeyWrite, IntPtr.Zero, out key, out disposition);
                if (code != 0) throw Error(code, "Schreiben von " + this);
                code = RegSetValueExW(key, name, 0, value.Type, value.Data, (uint)value.Data.Length);
                RegCloseKey(key);
                if (code != 0) throw Error(code, "Schreiben von " + this + "\\" + name);
            }

            public void Delete(string name)
            {
                IntPtr key;
                int code = RegOpenKeyExW(root, path, 0, KeyWrite, out key);
                if (code == NotFound) return;
                if (code != 0) throw Error(code, "Löschen in " + this);
                code = RegDeleteValueW(key, name);
                RegCloseKey(key);
                if (code != 0 && code != NotFound) throw Error(code, "Löschen von " + this + "\\" + name);
            }

            public void DeleteAll()
            {
                int code = RegDeleteTreeW(root, path);
                if (code != 0 && code != NotFound) throw Error(code, "Löschen von " + this);
            }
        }

        public sealed class Value
        {
            public uint Type;
            public byte[] Data;
            public static Value Text(string text) { return new Value { Type = 1, Data = System.Text.Encoding.Unicode.GetBytes(text + "\0") }; }
            public static Value Number(int number) { return new Value { Type = 4, Data = BitConverter.GetBytes(number) }; }
            public int AsNumber { get { return Type == 4 && Data.Length == 4 ? BitConverter.ToInt32(Data, 0) : 0; } }
            public override string ToString()
            {
                if (Type == 4) return AsNumber.ToString();
                return Type == 1 || Type == 2 ? System.Text.Encoding.Unicode.GetString(Data, 0, Data.Length).TrimEnd('\0') : "Typ " + Type + ", " + Data.Length + " Bytes";
            }
        }

        /// <summary>Opens a folder with the right to add files and folders, without adding any. Null means yes. For a missing folder the one above it counts.</summary>
        public static string FolderWriteError(string path)
        {
            var handle = CreateFileW(path, 0x0002 | 0x0004, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
            if (handle == Invalid)
            {
                int code = Marshal.GetLastWin32Error(), parent = path.LastIndexOf('\\');
                return code == NotFound && parent > 2 ? FolderWriteError(path.Substring(0, parent)) : Error(code, path).Message;
            }
            CloseHandle(handle);
            return null;
        }

        /// <summary>Opens an existing file for writing, without changing it. Null means it can be written.</summary>
        public static string FileWriteError(string path)
        {
            var file = CreateFileW(path, 0x40000000, 7, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
            if (file == Invalid) return Error("Schreiben von " + path).Message;
            CloseHandle(file);
            return null;
        }

        /// <summary>Who may read and write a file or folder, in the notation of Windows (SDDL).</summary>
        public static string Rights(string path)
        {
            uint size, length;
            GetFileSecurityW(path, 4, null, 0, out size);
            var descriptor = new byte[size];
            if (size == 0 || !GetFileSecurityW(path, 4, descriptor, size, out size)) throw Error("Rechte von " + path);
            IntPtr text;
            if (!ConvertSecurityDescriptorToStringSecurityDescriptorW(descriptor, 1, 4, out text, out length)) throw Error("Rechte von " + path);
            try { return Marshal.PtrToStringUni(text); } finally { LocalFree(text); }
        }

        /// <summary>File contents, or null if there is no such file.</summary>
        public static byte[] ReadAll(string path)
        {
            var file = CreateFileW(path, 0x80000000, 1, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
            if (file == Invalid)
            {
                int code = Marshal.GetLastWin32Error();
                if (code == NotFound || code == PathNotFound) return null;
                throw Error(code, "Lesen von " + path);
            }
            try
            {
                long size;
                uint done;
                if (!GetFileSizeEx(file, out size)) throw Error("Lesen von " + path);
                var data = new byte[size];
                if (!ReadFile(file, data, (uint)size, out done, IntPtr.Zero)) throw Error("Lesen von " + path);
                if (done != size) throw new Exception(path + " wurde nicht vollständig gelesen.");
                return data;
            }
            finally { CloseHandle(file); }
        }

        /// <summary>Replaces the contents. An existing file keeps its rights.</summary>
        public static void WriteAll(string path, byte[] data)
        {
            var file = CreateFileW(path, 0x40000000, 0, IntPtr.Zero, 2, 0x80, IntPtr.Zero);
            if (file == Invalid) throw Error("Schreiben von " + path);
            uint done;
            bool ok = WriteFile(file, data, (uint)data.Length, out done, IntPtr.Zero);
            int code = Marshal.GetLastWin32Error();
            CloseHandle(file);
            if (!ok || done != data.Length) throw Error(code, "Schreiben von " + path);
        }

        public static void CreateFolder(string path)
        {
            if (!CreateDirectoryW(path, IntPtr.Zero) && Marshal.GetLastWin32Error() != AlreadyExists) throw Error("Anlegen von " + path);
        }

        /// <summary>Names of the matching files, or of the folders instead. Empty if the folder is missing.</summary>
        public static List<string> List(string folder, string pattern, bool folders = false)
        {
            var names = new List<string>();
            FindData data;
            var find = FindFirstFileExW(folder + "\\" + pattern, 0, out data, 0, IntPtr.Zero, 0);
            if (find == Invalid)
            {
                int code = Marshal.GetLastWin32Error();
                if (code == NotFound || code == PathNotFound || code == NotAFolder) return names;
                throw Error(code, "Auflisten von " + folder);
            }
            try
            {
                do { if ((data.Attributes & 0x10) != 0 == folders && data.Name != "." && data.Name != "..") names.Add(data.Name); } while (FindNextFileW(find, out data));
                int code = Marshal.GetLastWin32Error();
                if (code != NoMoreFiles) throw Error(code, "Auflisten von " + folder);
            }
            finally { FindClose(find); }
            return names;
        }

        public static void DeleteFile(string path)
        {
            if (DeleteFileW(path)) return;
            int code = Marshal.GetLastWin32Error();
            if (code != NotFound && code != PathNotFound) throw Error(code, "Löschen von " + path);
        }

        public static void DeleteEmptyFolder(string path)
        {
            if (RemoveDirectoryW(path)) return;
            int code = Marshal.GetLastWin32Error();
            if (code != NotFound && code != PathNotFound && code != NotEmpty && code != NotAFolder) throw Error(code, "Löschen von " + path);
        }
    }
}
