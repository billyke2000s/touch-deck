using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TouchDeck.Core
{
    /// <summary>Restarts only present HID touchscreen collections, never a USB hub or other HID devices.</summary>
    public static class TouchscreenRecovery
    {
        static readonly SemaphoreSlim Gate = new(1, 1);

        // The HID Digitizer/Touch Screen usage is defined by Windows, not a vendor ID or localized device name.
        // Use instance IDs with PnPUtil so this also works on the app's minimum Windows 10 2004 version.
        internal const string RecoveryScript = """
            $ErrorActionPreference = 'Stop'
            try {
                Import-Module (Join-Path $PSHOME 'Modules\PnpDevice\PnpDevice.psd1') -ErrorAction Stop
                $tool = Join-Path ([Environment]::SystemDirectory) 'pnputil.exe'
                $matched = 0
                $failed = 0
                foreach ($device in @(Get-PnpDevice -PresentOnly -Class HIDClass)) {
                    $ids = @()
                    foreach ($key in @('DEVPKEY_Device_CompatibleIds', 'DEVPKEY_Device_HardwareIds')) {
                        $property = Get-PnpDeviceProperty -InstanceId $device.InstanceId -KeyName $key -ErrorAction SilentlyContinue
                        if ($property) { $ids += @($property.Data) }
                    }
                    if ($ids -notcontains 'HID_DEVICE_UP:000D_U:0004') { continue }
                    $matched++
                    & $tool /restart-device $device.InstanceId | Out-Null
                    if ($LASTEXITCODE -ne 0) { $failed++ }
                }
                if ($matched -eq 0) { exit 2 }
                if ($failed -gt 0) { exit 3 }
                exit 0
            } catch { exit 4 }
            """;

        public static async Task<string> RestartAsync()
        {
            if (!await Gate.WaitAsync(0)) return "Touchscreen recovery is already running.";
            try
            {
                return await Task.Run(async () =>
                {
                    string windowsPowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                    string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(RecoveryScript));
                    // Elevate only the narrow repair operation; the deck, macros and remote server stay unprivileged.
                    using var process = Process.Start(new ProcessStartInfo(windowsPowerShell,
                        "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + encoded)
                    {
                        UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                        WorkingDirectory = Environment.SystemDirectory,
                    });
                    if (process == null) return "Could not start touchscreen recovery.";
                    await process.WaitForExitAsync();
                    return process.ExitCode switch
                    {
                        0 => "Touchscreens restarted. Try touching your screen.",
                        2 => "No connected standard HID touchscreen was detected.",
                        3 => "One or more touchscreens could not be restarted. Try reconnecting the USB cable.",
                        _ => "Windows could not complete touchscreen recovery.",
                    };
                });
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return "Touchscreen recovery cancelled (administrator approval required)."; }
            catch (Exception ex) { AppHost.Log(ex); return "Touchscreen recovery failed. See error.log."; }
            finally { Gate.Release(); }
        }
    }
}
