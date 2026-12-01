using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace SysWeaver
{
    /// <summary>
    /// Seal (or unseal) the secrets in credential files, bound to this machine (TPM or a software fallback), see SysWeaver.SealedValue and SysWeaver.CredentialFileSealer.
    /// </summary>
    internal static class SwSealProgram
    {
        //  Process exit codes, 0 = success, non-zero (1-255) = failure.
        //  0-2 are the same as SysWeaver.CommandLine FilesToFolderTool.ExitSuccess / ExitGenericError / ExitInvalidArguments.

        /// <summary>
        /// Exit code: success (also returned when help was requested), files in an unknown format or values that are already sealed (unsealed) are not errors.
        /// </summary>
        const int ExitSuccess = 0;
        /// <summary>
        /// Exit code: generic error (an exception).
        /// </summary>
        const int ExitGenericError = 1;
        /// <summary>
        /// Exit code: invalid command line (no arguments, an unknown option or a folder that doesn't exist).
        /// </summary>
        const int ExitInvalidArguments = 2;
        /// <summary>
        /// Exit code: one or more files or values failed (ex: can't be read / written, or a value can't be unsealed), those files are left unchanged.
        /// </summary>
        const int ExitFailed = 3;
        /// <summary>
        /// Exit code: refused (unseal not run by a human from an interactive console, the wrong code was typed, elevation was declined or there is no machine key).
        /// </summary>
        const int ExitRefused = 4;

        static readonly CommandLineArgument[] Arguments =
        [
            FileCommandLineArgument.MultipleExisting("Files", true, null, "The credential files, can use wildcards (*,?), if a mask ends in + a recursive search is done. Multiple files / masks can be supplied, separated by a ; (not needed with -Info)"),
        ];

        static void WriteColor(ConsoleColor color, String text)
        {
            Console.ForegroundColor = color;
            Console.WriteLine(text);
            Console.ResetColor();
        }

        static void ShowSyntax()
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
            foreach (var x in CommandLine.SyntaxObject<SwSealParams>(Arguments))
                Console.WriteLine(x);
            Console.WriteLine();
            Console.WriteLine("Known formats (blank lines and lines starting with # or // are ignored):");
            Console.WriteLine("  key                         A single string (API token), the key is sealed.");
            Console.WriteLine("  user:key                    API keys, basic auth (or a single user), everything after the first : is sealed.");
            Console.WriteLine("  user:key[:tokens[:domain]]  Multiple lines, SimpleAuthorizer user lists, the key field is sealed.");
            Console.WriteLine("Password verifiers ($s1$..., not secrets) and legacy password hashes (44 chars Base64, no longer valid) are never sealed.");
            Console.WriteLine("-Force seals a single user:key line (no more fields) whose key looks like a password hash (a key of another system).");
            Console.WriteLine("Exit codes: 0 = success or help, 1 = error, 2 = invalid command line, 3 = some files / values failed, 4 = refused");
            Console.ResetColor();
        }

        static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                ShowSyntax();
                return ExitInvalidArguments;
            }
            CommandLine cmd;
            SwSealParams p;
            try
            {
                cmd = CommandLine.ParseObject(out p, args, Arguments);
            }
            catch (Exception ex)
            {
                WriteColor(ConsoleColor.Red, ex.Message);
                Console.WriteLine();
                ShowSyntax();
                return ExitInvalidArguments;
            }
            if (cmd == null)
            {
                ShowSyntax();
                return ExitSuccess;
            }
            int r;
            try
            {
                r = Run(args, cmd, p);
            }
            catch (Exception ex)
            {
                WriteColor(ConsoleColor.Red, ex.Message);
                r = ExitGenericError;
            }
            //  An elevated process (UAC) has it's own console window that closes on exit
            if (InteractiveGuard.OwnsConsole)
            {
                Console.WriteLine();
                Console.Write("Press any key to close..");
                Console.ReadKey(true);
                Console.WriteLine();
            }
            return r;
        }

        static int Run(String[] args, CommandLine cmd, SwSealParams p)
        {
            if (p.Info)
            {
                foreach (var line in PlatformTools.DescribeMachineKey())
                    Console.WriteLine(line);
                return ExitSuccess;
            }
            if ((cmd.Arguments.Length <= 0) || (cmd.Arguments[0].Item2 == null))
            {
                WriteColor(ConsoleColor.Red, "No files given.");
                Console.WriteLine();
                ShowSyntax();
                return ExitInvalidArguments;
            }
            var files = (IList<KeyValuePair<String, String>>)cmd.Arguments[0].Item2;
            var seal = !p.Unseal;
            var preview = p.Preview;
            Console.WriteLine("TPM: " + PlatformTools.DescribeTpm());
            if (files.Count <= 0)
            {
                WriteColor(ConsoleColor.Yellow, "No files found.");
                return ExitSuccess;
            }
            //  Access to the machine key
            if (seal)
            {
                //  A preview doesn't need the key (nothing is sealed)
                if (!preview)
                {
                    try
                    {
                        Console.WriteLine("The machine key is protected by: " + PlatformTools.MachineKeyMethod);
                    }
                    catch (Exception ex) when (!Environment.IsPrivilegedProcess)
                    {
                        WriteColor(ConsoleColor.Yellow, "Failed to access the machine key without elevation (" + ex.Message + ")");
                        return RunElevated(args);
                    }
                }
            }
            else
            {
                if (!PlatformTools.MachineKeyExists)
                {
                    WriteColor(ConsoleColor.Red, "There is no machine key on this machine, nothing can be unsealed!");
                    return ExitRefused;
                }
                //  Must be elevated..
                if (!Environment.IsPrivilegedProcess)
                    return RunElevated(args);
                //  ..and run by a human
                var reason = InteractiveGuard.Check();
                if (reason != null)
                {
                    WriteColor(ConsoleColor.Red, "Refusing to unseal, this must be run by a human from an interactive console: " + reason);
                    return ExitRefused;
                }
                var what = preview
                    ? String.Concat("preview unsealing ", files.Count.ToString(), " file(s), the start of the secrets will be displayed")
                    : String.Concat("unseal the secrets in ", files.Count.ToString(), " file(s), they will be stored as plain text");
                if (!InteractiveGuard.Challenge(what))
                {
                    WriteColor(ConsoleColor.Red, "Wrong code or cancelled, nothing done.");
                    return ExitRefused;
                }
                Console.WriteLine();
            }
            if (p.Force && !seal)
                WriteColor(ConsoleColor.Yellow, "-Force only applies when sealing, ignored.");
            return ProcessFiles(files, seal, preview, Math.Max(0, p.ShowChars), seal && p.Force);
        }

        sealed class Stats
        {
            public int Files;
            public int Changed;
            public int NothingToDo;
            public int Unknown;
            public int FailedFiles;
            public int Done;
            public int Skipped;
            public int Hashes;
            public int Verifiers;
            public int Failed;
        }

        static String Plain(String value, int showChars)
        {
            var n = Math.Min(showChars, value.Length / 4);
            return String.Concat("\"", value.AsSpan(0, n), "…\"");
        }

        static String Sealed(String value) => String.Concat("\"", value.AsSpan(0, Math.Min(value.Length, SealedValue.Prefix.Length + 8)), "…\"");

        static String Describe(CredentialSealItem x)
        {
            var what = x.Type switch
            {
                CredentialValueType.Key => "key",
                CredentialValueType.Verifier => "password verifier",
                CredentialValueType.LegacyHash => "password hash",
                _ => "password",
            };
            return x.User == null
                ? String.Concat("Line ", x.LineNumber.ToString(), ", ", what)
                : String.Concat("Line ", x.LineNumber.ToString(), ", ", what, " of ", x.User.ToQuoted());
        }

        /// <summary>
        /// True if -Force (not given) would seal the value (a single "user:key" line without more fields)
        /// </summary>
        static bool CanForce(String fileName, CredentialFileSealResults r, bool force)
        {
            if (force || (r.Format != CredentialFileFormat.UserKey))
                return false;
            try
            {
                return CredentialFileSealer.Process(fileName, true, true, true).Items.Any(x => x.Forced);
            }
            catch
            {
                return false;
            }
        }

        static int ProcessFiles(IList<KeyValuePair<String, String>> files, bool seal, bool preview, int showChars, bool force)
        {
            var s = new Stats();
            var verb = seal ? "seal" : "unseal";
            if (preview)
                WriteColor(ConsoleColor.Magenta, "Preview, no files are changed.");
            foreach (var file in files)
            {
                ++s.Files;
                var name = file.Value;
                CredentialFileSealResults r;
                try
                {
                    r = CredentialFileSealer.Process(file.Key, seal, preview, force);
                }
                catch (Exception ex)
                {
                    ++s.FailedFiles;
                    WriteColor(ConsoleColor.Red, name + ": Failed: " + ex.Message);
                    continue;
                }
                if (r.Format == CredentialFileFormat.Unknown)
                {
                    ++s.Unknown;
                    WriteColor(ConsoleColor.DarkGray, name + ": Ignored, unknown format (" + r.Reason + ").");
                    continue;
                }
                Console.WriteLine(name + ": " + r.Format switch
                {
                    CredentialFileFormat.Key => "Key",
                    CredentialFileFormat.UserKey => "User:Key",
                    _ => "User list (" + r.Items.Select(x => x.LineNumber).Distinct().Count() + " users)",
                });
                bool anyFailed = false;
                bool anyChange = false;
                foreach (var x in r.Items)
                {
                    var d = "  " + Describe(x);
                    switch (x.Result)
                    {
                        case CredentialSealResult.Sealed:
                            ++s.Done;
                            anyChange = true;
                            var forced = x.Forced ? " (forced, looks like a password hash)" : "";
                            if (preview)
                                WriteColor(ConsoleColor.Green, String.Concat(d, ": will be sealed", forced, " ", Plain(x.From, showChars), " => \"", SealedValue.Prefix, "…\""));
                            else
                                WriteColor(ConsoleColor.Green, String.Concat(d, ": sealed", forced, "."));
                            break;
                        case CredentialSealResult.Unsealed:
                            ++s.Done;
                            anyChange = true;
                            if (preview)
                                WriteColor(ConsoleColor.Green, String.Concat(d, ": will be unsealed ", Sealed(x.From), " => ", Plain(x.To, showChars)));
                            else
                                WriteColor(ConsoleColor.Green, d + ": unsealed.");
                            break;
                        case CredentialSealResult.AlreadySealed:
                            ++s.Skipped;
                            Console.WriteLine(d + ": already sealed, ignored.");
                            break;
                        case CredentialSealResult.NotSealed:
                            ++s.Skipped;
                            Console.WriteLine(d + ": not sealed, ignored.");
                            break;
                        case CredentialSealResult.LegacyHash:
                            ++s.Hashes;
                            WriteColor(ConsoleColor.Yellow, d + ": is a legacy password hash, ignored (these are no longer valid, use a \"$s1$...\" verifier instead)." + (CanForce(file.Key, r, force) ? " If it's a key of another system, seal it with -Force." : ""));
                            break;
                        case CredentialSealResult.Verifier:
                            ++s.Verifiers;
                            Console.WriteLine(d + ": not sealed (a verifier isn't a secret).");
                            break;
                        default:
                            ++s.Failed;
                            anyFailed = true;
                            WriteColor(ConsoleColor.Red, String.Concat(d, ": failed to ", verb, ": ", x.Error));
                            break;
                    }
                }
                if (anyFailed)
                {
                    ++s.FailedFiles;
                    WriteColor(ConsoleColor.Red, "  The file was not changed.");
                    continue;
                }
                if (r.Written || (preview && anyChange))
                    ++s.Changed;
                else
                    ++s.NothingToDo;
            }
            //  Stats
            Console.WriteLine();
            WriteColor(ConsoleColor.Cyan, preview ? "Summary (preview, nothing was changed):" : "Summary:");
            var done = seal ? "sealed" : "unsealed";
            Console.WriteLine(String.Concat("  Files:  ", s.Files.ToString(), " found, ", s.Changed.ToString(), preview ? " would be changed, " : " changed, ", s.NothingToDo.ToString(), " nothing to do, ", s.Unknown.ToString(), " unknown format, ", s.FailedFiles.ToString(), " failed."));
            Console.WriteLine(String.Concat("  Values: ", s.Done.ToString(), preview ? " would be " + done : " " + done, ", ", s.Skipped.ToString(), seal ? " already sealed, " : " not sealed, ", s.Hashes.ToString(), " legacy hashes ignored, ", s.Verifiers.ToString(), " verifiers not sealed, ", s.Failed.ToString(), " failed."));
            return (s.FailedFiles > 0) ? ExitFailed : ExitSuccess;
        }

        #region Elevation

        /// <summary>
        /// Run this command line elevated (UAC prompt on Windows, sudo on Linux) and wait for it to exit
        /// </summary>
        static int RunElevated(String[] args)
        {
            Console.WriteLine("Running elevated..");
            var a = new List<String>();
            //  The elevated process may start in another folder, use absolute file masks
            foreach (var x in args)
                a.Add(((x.Length > 0) && (x[0] != '-') && (x[0] != '/')) ? String.Join(';', x.Split(';').Select(m => String.IsNullOrWhiteSpace(m) ? m : Path.GetFullPath(m.Trim()))) : x);
            try
            {
                var c = InteractiveGuard.RunElevated(a);
                if (c == ExitSuccess)
                    WriteColor(ConsoleColor.Green, "The elevated process completed successfully.");
                else
                    WriteColor(ConsoleColor.Red, "The elevated process failed with exit code " + c + ".");
                return c;
            }
            catch (Win32Exception ex)
            {
                WriteColor(ConsoleColor.Red, "Failed to run elevated: " + ex.Message);
                return ExitRefused;
            }
        }

        #endregion//Elevation
    }
}
