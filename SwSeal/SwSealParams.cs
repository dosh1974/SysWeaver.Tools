namespace SysWeaver
{
    /// <summary>
    /// The command line options of SwSeal (parsed by SysWeaver.CommandLine, the XML docs of the public properties are the help text).
    /// </summary>
    sealed class SwSealParams
    {
        /// <summary>
        /// If true, the files are unsealed instead of sealed.
        /// Requires elevation (UAC / sudo) and must be run by a human from an interactive console (a random code must be typed), it can't be run from a script.
        /// </summary>
        public bool Unseal { get; set; } = false;

        /// <summary>
        /// If true, nothing is changed, only shows what would happen ("start of current value" => "start of new value").
        /// </summary>
        public bool Preview { get; set; } = false;

        /// <summary>
        /// If true, a file with a single "user:key" line (no more fields, not a user list) whose key looks like a legacy password hash (44 chars Base64) is sealed anyway, ex: a key of another system.
        /// User lists and "user:key:tokens" lines are never forced.
        /// </summary>
        public bool Force { get; set; } = false;

        /// <summary>
        /// The max number of characters of a plain text secret that is shown in a preview (never more than a quarter of the secret).
        /// </summary>
        public int ShowChars { get; set; } = 4;

        /// <summary>
        /// If true, only show information about the TPM (version, manufacturer, firmware, if it can be used), the software fallback and the machine key, nothing is changed (no files are needed).
        /// </summary>
        public bool Info { get; set; } = false;
    }
}
