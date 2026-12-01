# SwSeal

[⬆ SysWeaver.Tools overview](../README.md)

> Seals (or unseals) the secrets in credential files, in place, bound to this machine (TPM or a software fallback).

| | |
|---|---|
| **Layer** | Tool (command line) |
| **Kind** | Command line tool |

## Purpose

Keeps the keys and passwords in a key folder (ex: `C:\Keys`) unreadable when the files are copied to another machine (backups, info stealers). A sealed value is `!SwSealed1!` followed by Base64 data, encrypted with the per machine key of `PlatformTools.Encrypt` (see `SysWeaver.SealedValue`). `ApiKeyParams`, `CredentialParams`, the SimpleAuthorizer user lists and the other SysWeaver secret readers unseal transparently, so a service keeps working after its key files are sealed.

## How it fits into SysWeaver

The file handling is `SysWeaver.CredentialFileSealer` (SysWeaver.Common), the same code is used by the `seal` / `unseal` verbs of every service host and by the server manager (key uploads are sealed before they are written).

## Using it

```
SwSeal [-Unseal] [-Preview] [-Force] [-ShowChars 4] <Files>
SwSeal -Info

  Files       Credential files, wildcards (*, ?), a trailing + searches sub folders, several masks separated by ;
  -Unseal     Unseal instead of seal (elevated, interactive only, see below)
  -Preview    Change nothing, only show what would happen ("start of value" => "start of new value")
  -Force      Also seal a single "user:key" line whose key looks like a legacy password hash (a key of another system)
  -ShowChars  Max number of plain text characters shown in a preview (never more than a quarter of a secret)
  -Info       Only show the TPM (version, manufacturer, firmware, can it be used), the software fallback and the machine key (sealed by, access); nothing is changed
```

Example: `SwSeal -Preview C:\Keys\*.txt+` then `SwSeal C:\Keys\*.txt+`. Every run starts with a one line TPM summary (ex: "TPM: TPM 2.0 (INTC (Intel), firmware 600.18.0.0)", or the software fallback that is used without a usable TPM).

Known formats (blank lines and lines starting with `#` or `//` are kept as is):

| Format | Example | Sealed part |
|---|---|---|
| Single string (API token) | `sk-abc123` | the whole value |
| User:Key (API keys, basic auth) | `user:password` | everything after the first `:` (it can also be a single SimpleAuthorizer user, they can't be told apart, the readers handle both) |
| SimpleAuthorizer user list (several lines) | `user:key:tokens:domain` | the key field of each line |

Plain text keys and passwords are sealed. Password verifiers (`$s1$...`) are never sealed, they aren't secrets (they can't be used to sign in); sealed verifiers are still unsealed by `-Unseal`. A legacy password hash (44 chars Base64) is not sealed, a warning is shown (these hashes are no longer valid, sealing would only hide that). A key of another system can look exactly like one (32 bytes in Base64): `-Force` seals it when the file is a single `user:key` line with no more fields (ex: `SwSeal -Force C:\Keys\OtherSystem.txt`). User lists and `user:key:tokens` lines are never forced. Files in any other format (ex: `.pem`, json) are ignored with a message, as are values that are already sealed (or, when unsealing, not sealed). A summary is shown at the end.

Files are rewritten safely (`AtomicFile.Replace`: a new file and a backup copy are written before the rename), keeping the encoding, BOM, line endings and comments; a file where any value fails is left unchanged.

Sealing elevates (UAC / sudo) only if the machine key can't be used without it. Unsealing always runs elevated and is refused unless it's run by a human from an interactive console (no redirected input / output, no script hosts or `cmd /c`, `bash -c` etc in the parent processes) and the random code it shows is typed.

Exit codes: 0 success (unknown formats and nothing to do are not errors), 1 error, 2 invalid command line, 3 some files / values failed, 4 refused (not interactive, wrong code, elevation declined, or no machine key when unsealing), see [EXIT CODES](../README.md#exit-codes).

## Limitations and considerations

- Sealed files only work on the machine that sealed them: seal key files on the target machine, never copy sealed files (or a sealed key folder) to another machine. Restore the machine key with `restore_tpm` (service host verb) after re-installing a machine.
- A "user:key" line where the key contains `:` or `|` is sealed as a whole (everything after the first `:`), in a user list only up to the next `:` / `|`.

## Relationships

- **Project:** [`SwSeal.csproj`](SwSeal.csproj)
- **Builds on:** [SysWeaver.CommandLine](https://github.com/dosh1974/SysWeaver/blob/main/SysWeaver.CommandLine/README.md), [SysWeaver.Common](https://github.com/dosh1974/SysWeaver/blob/main/SysWeaver.Common/README.md) (and its Windows / Linux platform tools)
