using System;
using System.Diagnostics;
using System.IO;
using BepInEx;
using HarmonyLib;
using ProjectM;
using ProjectM.Shared;
using ProjectM.UI;

namespace ServerLaunchFix
{
    // The game stops waiting for the local server before BepInEx is done generating its interop assemblies
    [HarmonyPatch]
    static class LocalServerWait
    {
        private static readonly Stopwatch Elapsed = new();
        private static bool _isWaiting;
        private static int _messageSecond;
        private static string _message;

        [HarmonyPatch(typeof(ClientBootstrapSystem), nameof(ClientBootstrapSystem.UpdateConnectRequest))]
        [HarmonyPrefix]
        static bool DelayConnect(ClientBootstrapSystem __instance)
        {
            try
            {
                _isWaiting = IsLocalServerStarting(__instance);
            }
            catch (Exception e)
            {
                _isWaiting = false;
                ServerLaunchFixPlugin.Instance.Log.LogError($"Unable to check if the local server is ready: {e}");
            }

            if (!_isWaiting)
                Elapsed.Reset();
            else
                Elapsed.Start();
            return !_isWaiting;
        }

        [HarmonyPatch(typeof(ConnectingView), nameof(ConnectingView.Update))]
        [HarmonyPostfix]
        static void ShowMessage(ConnectingView __instance)
        {
            if (!_isWaiting) return;

            var second = (int)Elapsed.Elapsed.TotalSeconds;
            if (_message == null || second != _messageSecond)
            {
                _messageSecond = second;
                _message = $"{CurrentStep()} ({Elapsed.Elapsed:m\\:ss})";
            }

            // The game rewrites its own text every frame
            __instance.LoadingMessage.ForceSet(_message);
        }

        private static string CurrentStep()
        {
            try
            {
                var profileDir = Path.GetDirectoryName(Paths.BepInExRootPath);
                var serverInterop = Path.Combine(profileDir, "BepInEx_Server", "interop");

                // BepInEx writes the hash last, so it is missing or older than the folder during a build
                var hashFile = Path.Combine(serverInterop, "assembly-hash.txt");
                if (Directory.GetLastWriteTimeUtc(serverInterop) <= File.GetLastWriteTimeUtc(hashFile))
                    return "Starting the local server";

                var written = Directory.GetFiles(serverInterop, "*.dll").Length;
                if (written == 0)
                    return "Building the server's interop assemblies, this can take several minutes";

                var total = Directory.GetFiles(Path.Combine(Paths.BepInExRootPath, "interop"), "*.dll").Length;
                return $"Writing the server's interop assemblies: {written}/{total}";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return "Starting the local server";
            }
        }

        private static bool IsLocalServerStarting(ClientBootstrapSystem system)
        {
            if (system.ClientState != ClientState.StartingUp) return false;

            var server = system.GameBootstrap?._DedicatedServerProcess;
            return server != null && !server.HasProcessExited() && !File.Exists(BootstrapUtility.SERVER_STARTUP_FILE);
        }
    }
}
