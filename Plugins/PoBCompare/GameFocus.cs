// <copyright file="GameFocus.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PoBCompare
{
    using System;
    using System.Runtime.InteropServices;
    using GameHelper;

    /// <summary>
    ///     Reads the focused window on every call. Core.Process.Foreground is only refreshed
    ///     once per second, which hides the window whenever the focus changes in between.
    /// </summary>
    internal static class GameFocus
    {
        private static nint gameWindow;

        /// <summary>True while the player is in the game window.</summary>
        public static bool Game
        {
            get
            {
                var window = GetForegroundWindow();
                if (window == 0 || Core.Process.Pid == 0 || Owner(window) != Core.Process.Pid) return false;
                gameWindow = window;
                return true;
            }
        }

        /// <summary>True after a click into any window of the overlay.</summary>
        public static bool Overlay => GetForegroundWindow() is var window && window != 0 && Owner(window) == Environment.ProcessId;

        /// <summary>Gives the focus back to the game window the player came from. Sends no input.</summary>
        public static void Return()
        {
            if (gameWindow != 0 && Core.Process.Pid != 0 && Owner(gameWindow) == Core.Process.Pid) SetForegroundWindow(gameWindow);
        }

        private static uint Owner(nint window)
        {
            _ = GetWindowThreadProcessId(window, out var process);
            return process;
        }

        [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    }
}
