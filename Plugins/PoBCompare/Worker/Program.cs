// <copyright file="Program.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PobWorker
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Text.Json;

    /// <summary>Hosts one build per process. The working directory is PoB's src directory.</summary>
    internal static class Program
    {
        private const string Lua = "lua51.dll";

        private static int Main(string[] args)
        {
            Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
            try
            {
                var runtime = Path.GetFullPath("../runtime");
                var library = NativeLibrary.Load(Path.Combine(runtime, Lua));
                NativeLibrary.SetDllImportResolver(typeof(Program).Assembly, (name, _, _) => name == Lua ? library : 0);
                var state = luaL_newstate();
                if (state == 0) throw new OutOfMemoryException();
                try
                {
                    luaL_openlibs(state);
                    const string init = """
                        arg = {}
                        package.path = "../runtime/lua/?.lua;../runtime/lua/?/init.lua;./?.lua"
                        package.cpath = "../runtime/?.dll"
                        """;
                    var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "gear.lua")) + "\n"
                        + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "compare.lua"));
                    if (luaL_loadstring(state, init + "\n" + script) != 0 || lua_pcall(state, 0, 0, 0) != 0)
                    {
                        throw new InvalidOperationException(ReadString(state));
                    }

                    Call(state, "loadBuild", File.ReadAllText(args[0]));
                    while (Console.ReadLine() is { } line)
                    {
                        if (line.StartsWith('{')) Call(state, "sync", line);
                        else Call(state, "compare", JsonSerializer.Deserialize<string>(line) ?? "");
                    }
                }
                finally
                {
                    lua_close(state);
                }

                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { error = ex.Message }));
                return 1;
            }
        }

        // Item and build data are Lua string arguments, never executable code.
        private static void Call(nint state, string function, string value)
        {
            lua_getfield(state, -10002, function); // LUA_GLOBALSINDEX in Lua 5.1
            var data = Encoding.UTF8.GetBytes(value);
            lua_pushlstring(state, data, (nuint)data.Length);
            var result = lua_pcall(state, 1, 1, 0);
            var message = ReadString(state);
            lua_settop(state, 0);
            Console.WriteLine(result == 0 ? message : JsonSerializer.Serialize(new { error = message }));
        }

        private static string ReadString(nint state)
        {
            var ptr = lua_tolstring(state, -1, out var length);
            return Marshal.PtrToStringUTF8(ptr, checked((int)length)) ?? throw new InvalidDataException();
        }

        [DllImport(Lua)] private static extern nint luaL_newstate();
        [DllImport(Lua)] private static extern void luaL_openlibs(nint state);
        [DllImport(Lua)] private static extern void lua_close(nint state);
        [DllImport(Lua)] private static extern int luaL_loadstring(nint state, [MarshalAs(UnmanagedType.LPUTF8Str)] string code);
        [DllImport(Lua)] private static extern int lua_pcall(nint state, int args, int results, int handler);
        [DllImport(Lua)] private static extern void lua_getfield(nint state, int index, string key);
        [DllImport(Lua)] private static extern void lua_pushlstring(nint state, byte[] bytes, nuint length);
        [DllImport(Lua)] private static extern nint lua_tolstring(nint state, int index, out nuint length);
        [DllImport(Lua)] private static extern void lua_settop(nint state, int index);
    }
}
