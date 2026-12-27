# Build a Windows release

Maintainers can also select **Actions → Publish Windows release → Run workflow** on `main`. Review the version, license notices and [release notes](release-notes.md) before doing so. This manual workflow builds, tests and publishes the checked-out commit. It does not overwrite an existing release. The steps below describe a local build.

Start with a clean checkout of the desired tag on Windows x64. Use the versions listed in the [build instructions](../README.md#build-and-test). Run the build, license collection and tests there. Windows PowerShell 5.1 must allow the local test scripts to run. If using PowerShell 7, pass the current execution policy to child processes before testing with `$env:PSExecutionPolicyPreference = (Get-ExecutionPolicy).ToString()`.

Verify that the version in the manifest matches the package, review the tracked files and commit the source changes. Run the following from the repository root.

```powershell
python -B scripts/package-release.py
Get-FileHash dist/*.zip -Algorithm SHA256
```

The packager uses the Git commit for source, adds the built EXE and dashboard bundles for Windows, and creates two ZIPs plus `SHA256SUMS.txt`. The Windows ZIP contains all the corresponding source for convenience. No local session files, profile, QA output or installed dependencies should be present. Check both archives against the source tree, verify the checksums and test a newly extracted Windows copy before publishing a matching tag. The executable is unsigned.
