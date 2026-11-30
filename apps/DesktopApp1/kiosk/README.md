# Project X Windows kiosk setup

This setup uses Windows Assigned Access multi-app restricted experience for a WPF desktop app. It launches Project X automatically in a managed standard `Kiosk` account and allows Windows shutdown for the lock screen's shutdown button. Payment is made by scanning the QR code with a separate phone; the kiosk does not launch a browser. The kiosk profile hides the taskbar and restricts the account to the configured apps. It does not change the Windows shell for administrator accounts.

## Requirements

- Windows 10 version 1709 or later, or Windows 11, with Assigned Access support. Windows Pro, Enterprise, and Education are supported for Assigned Access. This project workspace is currently on Windows 10 Pro 22H2.
- Install the complete, signed publish folder under `C:\Program Files\ProjectX` before applying configuration.
- Apply/restore must run as LocalSystem through an approved provisioning package, MDM, or a SYSTEM PowerShell session. Elevated Administrator alone is not sufficient for the MDM Bridge WMI provider.
- Keep a separate administrator account and recovery access available. Do not apply this profile to a device without a tested recovery route.

## Protect the Windows clock

The kiosk account must remain a standard user. In Local Security Policy or device policy, configure **Change the system time** so only Administrators and `LOCAL SERVICE` have the right; do not grant it to the kiosk account or the Users group. Restrict **Change the time zone** to the administrator account as well. Keep `LOCAL SERVICE` assigned to the system-time right so Windows Time can synchronize. Apply the policy before the kiosk user signs in.

Project X uses a monotonic clock while running, estimates offline time across restart from the PC clock and saved checkpoint, and synchronizes to the API server when online. A standard kiosk user is prevented from changing the Windows clock by the policy above. A local administrator or someone who can change firmware/RTC settings can still alter it; those actions need separate device administration controls.

## Generate and review

From an elevated PowerShell prompt, generate the XML without changing Windows:

```powershell
.\Configure-ProjectXKiosk.ps1
```

The script writes `ProjectX.AssignedAccess.xml` next to itself and checks that the installed app is under Program Files, its file and parent folders cannot be modified by kiosk-user groups, and the path contains no reparse points. Review the generated XML and confirm the path points to the installed, signed application. Edge is not part of the kiosk profile; payment is completed by scanning the lock-screen QR code with a separate phone.

## Apply

The Assigned Access CSP must be applied from LocalSystem. For a one-device pilot, Microsoft documents using PsExec to start an interactive SYSTEM PowerShell session:

```powershell
psexec.exe -i -s powershell.exe
```

Then run the script from that session:

```powershell
& 'C:\Path\To\ProjectXKiosk\Configure-ProjectXKiosk.ps1' -Apply
```

The script saves the previous Assigned Access configuration in `%ProgramData%\ProjectX\AssignedAccess\previous-configuration.json` before applying the new XML. Sign out or restart to activate the managed kiosk account. Project X's own dealer login remains the app authentication step; the Windows kiosk account is not an administrator account.

The generated profile includes only Project X and `shutdown.exe`. Assigned Access generates app restriction rules from the allowed-app list. The Project X tile is available in Start so an operator can reopen it if the window is closed; its automatic launch occurs at kiosk sign-in.

## Restore

Use the separate administrator/recovery session to launch a SYSTEM PowerShell session, then run:

```powershell
& 'C:\Path\To\ProjectXKiosk\Restore-ProjectXKiosk.ps1'
```

Sign out or restart Windows after restoring. The backup is retained for review. The Windows-managed Kiosk account may need separate cleanup after confirming the restored administrator sign-in works.

## Scope

Assigned Access provides a restricted user experience. The WPF app and its dealer login continue to run as before. This is not Shell Launcher: the Windows shell remains in place for the restricted account. Shell Launcher replaces Explorer with a desktop app but is limited to Enterprise/Education editions; the current Windows 10 Pro workstation does not support it. Do not combine Shell Launcher and Assigned Access on the same device.

The app itself still needs kiosk-session smoke checks before rollout: automatic launch, phone-based QR payment, offline use, lock-window shutdown/recovery, and behavior after closing the dashboard. Assigned Access restricts which apps the kiosk account can launch, but those user flows must be verified on a pilot device before broad deployment.
