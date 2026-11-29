

using SysWeaver.Compression;
using System;
using System.Collections.Generic;

namespace SysWeaver
{
    /// <summary>
    /// The command line options of Compress (parsed by SysWeaver.CommandLine FilesToFolderTool, the XML docs of the public fields are the help text).
    /// </summary>
    sealed class CompressParams
    {
        /// <summary>
        /// If true, only the best compression method is saved
        /// </summary>
        public bool OnlyBest = false;


        /// <summary>
        /// Skip a file if the compressed size is greater or equal to the original
        /// </summary>
        public bool OnlyBetter = false;

        /// <summary>
        /// If true, .png files are re-compressed with ZopfliPng (lossless, the result replaces the original in the output folder)
        /// </summary>
        public bool RecompressImages = true;

        /// <summary>
        /// If true, the original file is copied to the destination
        /// </summary>
        public bool CopyOriginal = false;

        /// <summary>
        /// The compression methods to use (HTTP codes, comma separated: br, gzip, zstd, deflate; unknown names are ignored), or use "org" to copy the original (or the type compressed version)
        /// </summary>
        public String Methods = "br,gzip,zstd";

        /// <summary>
        /// If true, web files (.js, .mjs, .css, .htm, .html, .xhtml, .json, .svg, .xml, .rss, .webmanifest) are minified with minify
        /// (//DEBUG_BEGIN .. //DEBUG_END blocks are removed from .js files first)
        /// </summary>
        public bool OptimizeWebFiles = true;

        /// <summary>
        /// If true, .glsl / .frag shaders are optimized (stripped, see MinifyShaders)
        /// </summary>
        public bool OptimizeShaders = true;

        /// <summary>
        /// If true, the tunable shader variables and iMouse control comments (that Effect Weaver reads from the source) aren't kept when optimizing shaders
        /// </summary>
        public bool RemoveShaderVars = false;

        /// <summary>
        /// If true, shaders are also minified with shader_minifier (renaming, inlining) when that is smaller than stripping them (comments and white space removed).
        /// Smaller, but its rewrites can break a shader (it compiles and renders black / hangs the GPU), so verify the results.
        /// </summary>
        public bool MinifyShaders = false;

        /// <summary>
        /// If true, compress the files (even if it by default wouldn't)
        /// </summary>
        public bool Force = false;

        /// <summary>
        /// If true, documentation files (README.md, ex: the one of a srcWeb folder) are processed too (other .md files always are, they can be data).
        /// By default they are skipped and the outputs an earlier run made for them (copies, compressed copies) are deleted from the destination folder
        /// </summary>
        public bool IncludeDocs = false;

        /// <summary>
        /// If true, a failed type specific step (minify, shader minifier, png) fails the run (exit code 4, an MSBuild error) instead of
        /// compressing the original file with a warning
        /// </summary>
        public bool FailOnTypeError = false;

        /// <summary>
        /// If set, .js / .mjs files (and html files, see JsInHtml) are converted to this JavaScript target with SysWeaver.Converter.Js (after minimizing, before compressing),
        /// ex: "es5", "es2017", "chrome 69", "chrome 69, safari 12".
        /// The output is minified without comments and polyfills are added for missing built-ins.
        /// </summary>
        public String JsTarget = null;

        /// <summary>
        /// JavaScript features to always transform (even if JsTarget supports them), separated by ',' (see JsConvert / SysWeaver.Converter.Js for the feature names).
        /// </summary>
        public String JsInclude = null;

        /// <summary>
        /// JavaScript features to never transform (even if JsTarget doesn't support them), separated by ','.
        /// </summary>
        public String JsExclude = null;

        /// <summary>
        /// If true (and JsTarget is set), the inline scripts and event handlers of .html / .htm / .xhtml files are converted too.
        /// </summary>
        public bool JsInHtml = true;

        internal SysWeaver.Converter.Js.JsConverterParams JsParams;

        /// <summary>
        /// The cache key of the JavaScript conversion step
        /// </summary>
        internal String JsCacheKey;

        internal ICompType[] CompTypes;

        internal List<Tuple<bool, IReadOnlyDictionary<String, CompressProgram.TypeCompressor>>> TypeCompressors;


        public String CacheKey => String.Concat(
            RecompressImages ? 'i' : '_',
            OptimizeWebFiles ? 'i' : '_',
            OptimizeShaders ? 'i' : '_',
            RemoveShaderVars ? 'i' : '_',
            MinifyShaders ? 'i' : '_',
            "");
    }

}


