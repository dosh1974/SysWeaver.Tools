using System;
using System.ComponentModel;
using System.IO;
using SysWeaver.Auth;

namespace SysWeaver
{
    /// <summary>
    /// Back up (or restore) the machine key and the data protection secrets of all applications on this computer, the same as the "backup_tpm" / "restore_tpm" service host verbs
    /// (see SysWeaver.Auth.MachineSecretsBackupConsole), but the password is always typed by the user.
    /// </summary>
    internal static class SwBackupSecretsProgram
    {
        //  Process exit codes, 0 = success, non-zero (1-255) = failure.
        //  0-2 are the same as SysWeaver.CommandLine FilesToFolderTool.ExitSuccess / ExitGenericError / ExitInvalidArguments.

        const int ExitSuccess = 0;
        const int ExitGenericError = 1;
        const int ExitInvalidArguments = 2;
        /// <summary>
        /// Exit code: refused (not run by a human from an interactive console, elevation declined), cancelled or the wrong code was typed.
        /// </summary>
        const int ExitRefused = 4;

        static readonly CommandLineArgument[] Arguments =
        [
            CommandLineArgument.Make<String>("Zip", true, null, "The backup file (a new file when backing up, it's never overwritten), not needed with -Info"),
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
            foreach (var x in CommandLine.SyntaxObject<SwBackupSecretsParams>(Arguments))
                Console.WriteLine(x);
            Console.WriteLine();
            Console.WriteLine("Backs up (or restores) the machine key and the data protection secrets of all applications on this computer to (from) a password protected zip file.");
            Console.WriteLine("Runs elevated (UAC / sudo), must be run by a human from an interactive console, the password is always typed (never on the command line).");
            Console.WriteLine(MachineSecretsBackup.PasswordPolicy.Describe());
            Console.WriteLine("Exit codes: 0 = success or help, 1 = error, 2 = invalid command line, 4 = refused or cancelled");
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
            SwBackupSecretsParams p;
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
            if (p.Info)
            {
                foreach (var line in PlatformTools.DescribeMachineKey())
                    Console.WriteLine(line);
                return ExitSuccess;
            }
            var zipArg = cmd.Arguments.Length > 0 ? cmd.Arguments[0].Item2 as String : null;
            if (String.IsNullOrWhiteSpace(zipArg))
            {
                WriteColor(ConsoleColor.Red, "No zip file given.");
                Console.WriteLine();
                ShowSyntax();
                return ExitInvalidArguments;
            }
            int r;
            try
            {
                r = Run(Path.GetFullPath(zipArg), p);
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

        static int Run(String zip, SwBackupSecretsParams p)
        {
            //  Must be elevated (the secrets of all applications, the machine key)..
            if (!Environment.IsPrivilegedProcess)
            {
                Console.WriteLine("Running elevated..");
                try
                {
                    var a = new System.Collections.Generic.List<String> { zip };
                    if (p.Restore)
                        a.Add("-Restore");
                    if (p.Preview)
                        a.Add("-Preview");
                    var c = InteractiveGuard.RunElevated(a);
                    WriteColor(c == ExitSuccess ? ConsoleColor.Green : ConsoleColor.Red, c == ExitSuccess ? "The elevated process completed successfully." : ("The elevated process failed with exit code " + c + "."));
                    return c;
                }
                catch (Win32Exception ex)
                {
                    WriteColor(ConsoleColor.Red, "Failed to run elevated: " + ex.Message);
                    return ExitRefused;
                }
            }
            //  ..and run by a human
            var reason = InteractiveGuard.Check();
            if (reason != null)
            {
                WriteColor(ConsoleColor.Red, "Refusing to run, this must be run by a human from an interactive console: " + reason);
                return ExitRefused;
            }
            int r;
            if (p.Restore)
            {
                //  Always a preview first, then the code (MachineSecretsBackupConsole.Restore)
                r = MachineSecretsBackupConsole.Restore(zip, null, p.Preview);
            }
            else
            {
                if (!p.Preview)
                {
                    if (File.Exists(zip))
                    {
                        WriteColor(ConsoleColor.Red, "The file " + zip.ToQuoted() + " already exists, will not overwrite it!");
                        return ExitInvalidArguments;
                    }
                    if (!InteractiveGuard.Challenge("export the machine key and the data protection secrets of all applications to " + zip.ToQuoted()))
                    {
                        WriteColor(ConsoleColor.Red, "Wrong code or cancelled, nothing done.");
                        return ExitRefused;
                    }
                    Console.WriteLine();
                }
                r = MachineSecretsBackupConsole.Backup(zip, null, p.Preview);
            }
            return r switch
            {
                MachineSecretsBackupConsole.ExitSuccess => ExitSuccess,
                MachineSecretsBackupConsole.ExitInvalidArguments => ExitInvalidArguments,
                MachineSecretsBackupConsole.ExitCancelled => ExitRefused,
                _ => ExitGenericError,
            };
        }
    }
}
