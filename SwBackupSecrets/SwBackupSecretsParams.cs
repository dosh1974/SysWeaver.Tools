namespace SysWeaver
{
    /// <summary>
    /// The command line options of SwBackupSecrets (parsed by SysWeaver.CommandLine, the XML docs of the public properties are the help text).
    /// </summary>
    sealed class SwBackupSecretsParams
    {
        /// <summary>
        /// If true, restore the machine key and the data protection secrets from the backup (a preview of the changes is always shown first, then a code must be typed), else create a new backup.
        /// </summary>
        public bool Restore { get; set; } = false;

        /// <summary>
        /// If true, nothing is changed, only shows what would be backed up / restored.
        /// </summary>
        public bool Preview { get; set; } = false;

        /// <summary>
        /// If true, only show information about the TPM (version, manufacturer, firmware, if it can be used), the software fallback and the machine key, nothing is changed (no zip file is needed).
        /// </summary>
        public bool Info { get; set; } = false;
    }
}
