# Speaker Mixer Lite

Speaker Mixer Lite mirrors your default Windows playback device to additional wired, USB, or Bluetooth outputs. It shows a separate Windows volume control and a direct, unsmoothed peak bar for each output. Five frequency bands show the default output's spectrum from 20 Hz to 20 kHz.

[Visit the Speaker Mixer website](https://speaker-mixer.vercel.app/)

## Windows compatibility

| Windows version | Requirement |
| --- | --- |
| 7 SP1 | .NET Framework 4.0 or later in the 4.x series |
| 8 and 8.1 | Included .NET Framework 4.x |
| 10 (recommended) | Included .NET Framework 4.x |
| 11 | Included .NET Framework 4.x |

Bluetooth speakers must already appear as playback devices in Windows. Lite uses one Bluetooth output at a time, including the default playback device if it is Bluetooth. Wired or USB outputs can be used alongside it. The app mirrors the shared-mode audio sent to the Windows default output. Bluetooth latency depends on the device and driver.

## Use

1. Open the portable `Speaker Mixer Lite.exe`, or run `Speaker Mixer Lite Setup.exe` to install for the current Windows user.
2. Select one or more additional outputs. The row marked **Windows default source** is where your regular audio plays.
3. Click **Start** and play audio in an app that uses the default output. Clear a checkbox to stop mirroring to that device. Click **Stop** to end all mirroring.

To remove an installed copy, open the Windows apps list, select **Speaker Mixer Lite**, and click **Uninstall**. On Windows 7 and 8, use **Control Panel → Programs and Features**.

## Build from source

Run `Build.ps1` from Windows PowerShell with a .NET Framework 4.0 C# compiler and the .NET Framework 4.0 reference assemblies. The script can locate the reference assemblies from the developer tools. Alternatively, extract the [Microsoft reference assembly package](https://www.nuget.org/packages/Microsoft.NETFramework.ReferenceAssemblies.net40/1.0.3) and pass its `build\.NETFramework\v4.0` folder.

```powershell
.\Build.ps1 -References 'C:\path\to\build\.NETFramework\v4.0'
```

Both executables are built into `dist`. The app uses the Windows Core Audio APIs and has no third-party runtime dependencies. The source is available under the [MIT License](LICENSE).
