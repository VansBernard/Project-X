# Desktop app production release

## Build a Windows x64 package

Create a file containing the deployed recovery **public** key in Base64-encoded DER SubjectPublicKeyInfo format. Do not use a test key or put a private key in the package. Then run from the repository root:

```powershell
.\apps\DesktopApp1\package-windows.ps1 -RecoveryPublicKeyPath 'C:\Path\To\recovery-public-key.txt'
```

The script publishes a self-contained .NET 8 WPF application into
`artifacts/desktop/win-x64`. The folder includes the .NET runtime and recovery
public key and must be distributed as a complete folder; this is a publish package, not an installer.
The first publish may need NuGet access to restore dependencies.

## Release gates

- Build and launch the published executable on a clean, supported Windows x64
  machine. Complete dealer login, device registration, license verification,
  payment, and recovery flows against the production API.
- The license verifier contains a default public key. Confirm it matches the
  production license signing key before release. Never ship a private key in
  the client package.
- Confirm the recovery public key matches the private key configured for the
  deployed API. The package script validates the RSA-4096 public key and puts
  only that public key beside the application executable.
- The client has no installer, update channel, or signing configuration yet.
  Select the distribution method and sign the final executable/package with
  the organization's trusted code-signing certificate before public release.
- Confirm the API and payment URLs in the desktop source are the intended
  production services. The app currently defaults to the deployed API URL.
- Review the generated folder for expected assets and verify upgrade,
  uninstall, and data-retention behavior once an installer is selected.

## Signing

Keep signing certificates and passwords outside the repository and build
artifacts. Sign only the final release output in a protected release pipeline,
then verify the signature and timestamp before publishing it.
