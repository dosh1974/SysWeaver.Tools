# SwBackupSecrets

[⬆ SysWeaver.Tools overview](../README.md)

> Backs up (or restores) the machine key and the data protection secrets of all applications on a computer to (from) a password protected zip file.

| | |
|---|---|
| **Layer** | Tool (command line) |
| **Kind** | Command line tool |

## Purpose

Every SysWeaver server has one machine key (sealed by the TPM) that seals its data protection secrets and sealed key files, and the data protection secrets protect user names, e-mail addresses, phone numbers and API keys. Losing the machine or its TPM loses all of them: this tool makes the one backup that brings them back.

## How it fits into SysWeaver

The same code as the `backup_tpm` / `restore_tpm` verbs of every service host (`SysWeaver.Auth.MachineSecretsBackup` and `MachineSecretsBackupConsole` in SysWeaver.Auth.Core), but the password is always typed at the keyboard, never given on the command line.

## Using it

```
SwBackupSecrets [-Restore] [-Preview] <Zip>
SwBackupSecrets -Info

  Zip       The backup file (a new file when backing up, never overwritten)
  -Restore  Restore from the backup instead of creating one
  -Preview  Change nothing, only show what would be backed up / restored
  -Info     Only show the TPM (version, manufacturer, firmware, can it be used), the software fallback and the machine key (sealed by, access), no elevation needed
```

- **Backup** (`SwBackupSecrets C:\Backup\Server1.zip`): lists the secrets that are backed up, asks for a code, then for the password (twice: at least 12 characters with upper and lower case letters and a number), writes the zip (AES-256, the password stretched with PBKDF2-SHA256, 1 000 000 iterations; about 15 MB) and verifies it before it's written. Secrets that can't be read are reported (exit code 1).
- **Restore** (`SwBackupSecrets -Restore C:\Backup\Server1.zip`): asks for the password, then always shows a preview of exactly what changes: the machine key (unchanged, installed, or a different working key replaced), every secret (unchanged, added, conflicting, re-sealed with a new machine key) and the files in the key folder with sealed values (they can't be read after the machine key is replaced). Then a random code must be typed; replacing a different machine key and replacing conflicting secrets each need a separate "YES". Every written secret is read back and verified, the previous machine key file is kept.
- **Preview** (`-Preview`): only the listing / the restore preview, nothing is written.
- **Info** (`-Info`): the TPM and machine key report, run it before the first backup of a server to check that the TPM is used. Backups and restores also start with a one line TPM summary.

The tool runs elevated (a UAC prompt on Windows, sudo on Linux), and refuses to run unless it's run by a person from an interactive console: no redirected input or output, no CI environment, no script host or shell running a script among the parent processes (`cmd /c`, `powershell -File`, `bash -c`, python, cron ...).

Exit codes: 0 success or help, 1 error (or some secrets couldn't be read), 2 invalid command line (ex: the zip exists), 4 refused or cancelled (not interactive, wrong code, elevation declined), see [EXIT CODES](../README.md#exit-codes).

## Limitations and considerations

- The backup holds every secret of the computer: anyone with the file and the password can read all protected data of a copy of the databases. Keep the file and the password apart.
- Applications that are configured to keep their data in other folders (the "AllAppFolders" config key) aren't found.
- Sealed key files are not in the backup (keep the plain files, or unseal them before replacing the machine key).

## Relationships

- **Project:** [`SwBackupSecrets.csproj`](SwBackupSecrets.csproj)
- **Builds on:** [SysWeaver.CommandLine](https://github.com/dosh1974/SysWeaver/blob/main/SysWeaver.CommandLine/README.md), [SysWeaver.Auth.Core](https://github.com/dosh1974/SysWeaver/blob/main/SysWeaver.Auth.Core/README.md)
