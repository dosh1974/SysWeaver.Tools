

using SysWeaver.Compression;
using SysWeaver.Serialization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Text.RegularExpressions;
using SysWeaver.Converter.Js;

namespace SysWeaver
{

    partial class CompressProgram
    {

        const int CacheDays = 60;
        const int TypeCacheDays = 60;
        
        /// <summary>
        /// Version for the pure compresson part
        /// </summary>
        const String Version = "1";
        
        /// <summary>
        /// Version for type specific transformation / compression
        /// </summary>
        const String TypeVersion = "4";

        /// <summary>
        /// Version of the shader optimization (added to the TypeVersion of shaders only, so other types keep their cached results).
        /// 9: "var:" annotations keep "unit" and "format" (the display of a value), the iMouse comments their optional range and unit parts.
        /// 8: shaders are stripped (shader_minifier only with MinifyShaders), Effect Weaver shaders keep working: the variable candidates, the iMouse channel comments, vertexMain, conditionals on compiler macros (__VERSION__), the snippet macros (EW_...) and the functions they use / named like snippets (Ew...), one top level declaration per line; no new overloads; the smallest of minimized (with / without aggressive inlining), stripped and the source.
        /// </summary>
        const String ShaderTypeVersion = "11";

        //  Process exit codes, 0 = success, non-zero (1-255) = failure.
        //  0 = success or help requested, 1 = an exception while processing, 2 = invalid command line (from SysWeaver.CommandLine FilesToFolderTool).

        /// <summary>
        /// Exit code: a file couldn't be compressed using any of the compression methods (with OnlyBest).
        /// </summary>
        const int ExitCompressFailed = 3;

        /// <summary>
        /// Exit code: the type specific step (minify, shader minifier, png) of a file failed (with FailOnTypeError).
        /// </summary>
        const int ExitTypeCompressFailed = 4;



        static readonly String ToolsFolder = Path.Combine(CommandLine.ExecutableFolder, "tools");

        /// <summary>
        /// https://github.com/google/zopfli
        /// </summary>
        static readonly String ToolZopFliPng = Path.Combine(ToolsFolder, "ZopfliPng.exe");
        
        /// <summary>
        /// https://github.com/tdewolff/minify/
        /// </summary>
        static readonly String ToolMinify = Path.Combine(ToolsFolder, "minify.exe");

        static readonly String ToolOptimizeShaders = Path.Combine(ToolsFolder, "glsl_optimizer.exe");

        /// <summary>
        /// https://github.com/laurentlb/shader-minifier
        /// </summary>
        static readonly String ToolMinimizeShaders = Path.Combine(ToolsFolder, "shader_minifier.exe");

        static readonly String ToolPreProcessorShaders = Path.Combine(ToolsFolder, "preprocessor.exe");


        internal delegate int TypeCompressor(String source, String dest, CompressParams p);

        static int CompressPng(String source, String dest, CompressParams p)
        {
            return ExternalProcess.Run(ToolZopFliPng, "-y -m " + source.ToQuoted() + " " + dest.ToQuoted());
        }

        static bool CanRemove(char c)
        {
            if (Char.IsLetterOrDigit(c))
                return false;
            if (c=='_')
                return false;
            return true;
        }

        static int ExtCompressShader(String source, String dest)
        {
            return ExternalProcess.Run(ToolOptimizeShaders, source.ToQuoted() + " " + dest.ToQuoted());

        }


        static int ExtMinimizeShader(String source, String dest, IEnumerable<String> keepFunctions = null, bool aggressive = true)
        {
            //  vertexMain: the entry point of the optional vertex stage (Effect Weaver), never removed or renamed (like keepFunctions).
            //  --no-overloading: 1.6.0 can create duplicate overloads (ex: two "float m(float,float)"), an invalid shader.
            var keep = String.Join(",", new[] { "main", "mainImage", "vertexMain" }.Concat(keepFunctions ?? Array.Empty<String>()).Distinct());
            return ExternalProcess.Run(ToolMinimizeShaders, "-o " + dest.ToQuoted() + "  --move-declarations --field-names xyzw " + (aggressive ? "--aggressive-inlining " : "") + "--format text --no-sequence --no-overloading --preserve-externals --no-renaming-list " + keep + " " + source.ToQuoted());
        }

        static readonly IReadOnlySet<Char> WhiteSpaces = ReadOnlyData.Set("\r\n\t ".ToCharArray());

        static int Minimize(String source, String dest, CompressParams p)
        {
            var ext = Path.GetExtension(source).FastToLower();
            String tempFile = null;
            if (ext.FastEquals(".js"))
            {
                var l = File.ReadAllLines(source);
                int c = l.Length;
                int o = 0;
                bool inDebug = false;
                var whiteSpaces = WhiteSpaces;
                for (int i = 0; i < c; ++i)
                {
                    var t = l[i];
                    var x = t.RemoveChars(whiteSpaces);
                    if (inDebug)
                    {
                        inDebug = !x.FastStartsWith("//DEBUG_END");
                        continue;
                    }
                    inDebug = x.FastStartsWith("//DEBUG_BEGIN");
                    if (inDebug)
                        continue;
                    l[o] = t;
                    ++o;
                }
                if (o != c)
                {
                    //  The folder is shared by every Compress process (parallel project builds) and can be removed by another process's
                    //  clean up between the runs ("Could not find a part of the path C:\ProgramData\SysWeaver_JsTemp\..." in parallel
                    //  builds, AS7-13): a folder of this process, created again right before the write
                    var data = Path.Combine(TempFolder.Get("JsTemp", 1), "p" + Environment.ProcessId);
                    String temp;
                    using (var rng = SecureRng.Get())
                        //  (GetGuid24 is base64: a '/' would be a sub folder that doesn't exist, every retry failing)
                        temp = Path.Combine(data, rng.GetGuid24().Replace('/', '_').Replace('+', '-') + ".js");
                    TempFolder.DeleteOnExit(temp);
                    Array.Resize(ref l, o);
                    for (int attempt = 0; ; ++attempt)
                    {
                        try
                        {
                            Directory.CreateDirectory(data);
                            File.WriteAllLines(temp, l);
                            break;
                        }
                        catch (DirectoryNotFoundException)
                        {
                            if (attempt >= 5)
                                throw;
                            Thread.Sleep(50);
                        }
                    }
                    source = temp;
                    tempFile = temp;
                }
            }
            if (Path.GetFileName(source).FastEquals("typescript.js"))
            { 
                File.Copy(source, dest, true);
                return 0;
            }
//            return ExternalProcess.Run(ToolMinify, "--js-keep-var-names --js-version 2019 --html-keep-default-attrvals --html-keep-document-tags --svg-precision 0 --js-precision 0 --json-precision 0 --json-keep-numbers -o " + dest.ToQuoted() + " " + source.ToQuoted());
            var res = ExternalProcess.Run(ToolMinify, "--html-keep-default-attrvals --html-keep-quotes --html-keep-document-tags --svg-precision 0 --js-precision 0 --json-precision 0 --json-keep-numbers -o " + dest.ToQuoted() + " " + source.ToQuoted());
            if (tempFile != null)
            {
                //  The process folder goes when its last file goes (another file of this process still in use: kept, deleted later)
                try
                {
                    File.Delete(tempFile);
                    Directory.Delete(Path.GetDirectoryName(tempFile));
                }
                catch
                {
                }
            }
            return res;
        }

        static readonly IReadOnlyDictionary<String, TypeCompressor> ImageCompressors = new Dictionary<string, TypeCompressor>(StringComparer.Ordinal)
        {
            { ".png", CompressPng },
        }.Freeze();

        static readonly IReadOnlyDictionary<String, TypeCompressor> WebCompressors = new Dictionary<string, TypeCompressor>(StringComparer.Ordinal)
        {
            { ".js", Minimize },
            { ".css", Minimize },
            { ".htm", Minimize },
            { ".html", Minimize },
            { ".json", Minimize },
            { ".mjs", Minimize },
            { ".rss", Minimize },
            { ".svg", Minimize },
            { ".webmanifest", Minimize },
            { ".xhtml", Minimize },
            { ".xml", Minimize },
        }.Freeze();

        static readonly IReadOnlyDictionary<String, TypeCompressor> ShadersCompressors = new Dictionary<string, TypeCompressor>(StringComparer.Ordinal)
        {
            { ".glsl", OptimizeShaders },
            { ".frag", OptimizeShaders },
        }.Freeze();


        static readonly IReadOnlyDictionary<String, bool> ForcedCompression = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            { ".jpg", true },
            { ".ico", true },
            { ".jpeg", true },
        }.Freeze();

        sealed class CompMeta
        {
            public long SrcSize { get; set; }
            public long Size { get; set; }
            public string Filename { get; set; }
            public String Ext { get; set; }
        }

        static Task<CompMeta> GetComp(String sourceFile, ICompType comp)
        {
            if (comp == null)
            {
                var l = new FileInfo(sourceFile).Length;
                return Task.FromResult(new CompMeta
                {
                    Filename = sourceFile,
                    Size = l,
                    SrcSize = l,
                    Ext = "",
                });
            }
            return FileMetaData.ProcessAsync<CompMeta>("Compress_" + comp.HttpCode, sourceFile, async (file, baseName, data) =>
            {
                //  If we have some cached data
                if (data != null)
                {
                    //  Validate the data and if ok use it
                    var fi = new FileInfo(data.Filename);
                    if (fi.Exists && (fi.Length == data.Size))
                        return null;
                }
                //  Need to create some new data
                var dest = baseName + "Comp." + (comp.FileExtensions?.FirstOrDefault() ?? ".dta");
                data = new CompMeta
                {
                    Filename = dest,
                };
                using (var s = new FileStream(sourceFile, FileMode.Open, FileAccess.Read))
                using (var d = new FileStream(dest, FileMode.Create, FileAccess.Write))
                {
                    data.SrcSize = s.Length;
                    await comp.CompressAsync(s, d, CompEncoderLevels.Best).ConfigureAwait(false);
                    data.Size = d.Length;
                }
                return data;
            }, CacheDays, Version);
        }


        static Task<CompMeta> GetTypeCompressor(String sourceFile, String extension, TypeCompressor comp, CompressParams opt)
        {
            return FileMetaData.ProcessAsync<CompMeta>("TypeCompress" + extension, sourceFile, (file, baseName, data) =>
            {
                //  If we have some cached data
                if (data != null)
                {
                    //  Validate the data and if ok use it
                    var fi = new FileInfo(data.Filename);
                    if (fi.Exists && (fi.Length == data.Size))
                        return null;
                }
                //  Need to create some new data
                var dest = baseName + "TypeComp" + extension;
                data = new CompMeta
                {
                    Filename = dest,
                };
                data.SrcSize = new FileInfo(sourceFile).Length;
                var r = comp(sourceFile, dest, opt);
                if (r == 0)
                {
                    data.Size = new FileInfo(dest).Length;
                }
                else
                {
                    data.Size = -1;
                }
                return data;
            }, TypeCacheDays, TypeVersion + (ShadersCompressors.ContainsKey(extension) ? "s" + ShaderTypeVersion : "") + opt.CacheKey);
        }

        static readonly IReadOnlySet<String> JsExtensions = ReadOnlyData.Set(".js", ".mjs");

        static readonly IReadOnlySet<String> HtmlExtensions = ReadOnlyData.Set(".html", ".htm", ".xhtml");

        /// <summary>
        /// Documentation files (by name, any case), skipped unless IncludeDocs: the developer docs next to the web / data files (ex:
        /// srcWeb/ui/README.md) would otherwise be embedded and served. Only README.md: other .md files can be data (message templates,
        /// snippet docs).
        /// </summary>
        static bool IsDoc(String filename) => String.Equals(filename, "README.md", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Delete the outputs an earlier run made for a file that is skipped now: the copy (only when the destination isn't the source
        /// folder, it would be the source file) and the compressed copies (file name + "." + a compression extension, ex: README.md.br).
        /// </summary>
        static void DeleteOutputs(IMessageHost msg, String sourceFile, String relSource, String destFolder, String filename)
        {
            if (!Directory.Exists(destFolder))
                return;
            var compExts = new HashSet<String>(CompManager.Extensions.Select(x => "." + x), StringComparer.OrdinalIgnoreCase);
            var sameFolder = String.Equals(Path.GetFullPath(destFolder).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(Path.GetDirectoryName(sourceFile)).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
            var dels = new List<String>();
            if (!sameFolder)
                dels.Add(Path.Combine(destFolder, filename));
            foreach (var f in Directory.EnumerateFiles(destFolder, filename + ".*"))
            {
                //  Only "<filename>.<compression ext>" (the mask also matches longer names)
                if (String.Equals(Path.GetFileNameWithoutExtension(f), filename, StringComparison.OrdinalIgnoreCase) && compExts.Contains(Path.GetExtension(f)))
                    dels.Add(f);
            }
            foreach (var f in dels)
            {
                if (!File.Exists(f))
                    continue;
                try
                {
                    File.Delete(f);
                    msg.AddMessage(Path.GetFileName(f).ToQuoted() + " deleted, " + relSource.ToQuoted() + " is a documentation file (use -IncludeDocs to keep it)");
                }
                catch (Exception ex)
                {
                    msg.AddMessage("Failed to delete " + f.ToQuoted() + ": " + ex.Message, MessageLevels.Warning);
                }
            }
        }

        /// <summary>
        /// Convert a JavaScript (or html) file to the JsTarget (cached), returns null or a negative size if the conversion failed.
        /// Diagnostics (warnings and errors) are printed in the canonical "origin : warning code : text" form (MSBuild).
        /// </summary>
        static Task<CompMeta> GetJsConverted(String sourceFile, String originalFile, String extension, CompressParams opt)
        {
            return FileMetaData.ProcessAsync<CompMeta>("JsConvert" + extension, sourceFile, (file, baseName, data) =>
            {
                if (data != null)
                {
                    var fi = new FileInfo(data.Filename);
                    if (fi.Exists && (fi.Length == data.Size))
                        return null;
                }
                var dest = baseName + "JsConv" + extension;
                data = new CompMeta
                {
                    Filename = dest,
                };
                data.SrcSize = new FileInfo(sourceFile).Length;
                var src = File.ReadAllText(sourceFile);
                var r = HtmlExtensions.Contains(extension)
                    ? JsHtmlConverter.Convert(src, opt.JsParams)
                    : JsConverter.Convert(src, opt.JsParams);
                var full = Path.GetFullPath(originalFile);
                //  The line numbers refer to the minimized file if the file was minimized first
                var minimized = !String.Equals(Path.GetFullPath(sourceFile), full, StringComparison.OrdinalIgnoreCase);
                foreach (var d in r.Diagnostics)
                {
                    if (d.Level == JsDiagnosticLevel.Info)
                        continue;
                    var where = d.Line > 0 && !minimized ? "(" + d.Line + "," + d.Column + ")" : "";
                    var kind = d.Level == JsDiagnosticLevel.Error ? "error" : "warning";
                    Console.Error.WriteLine(full + where + " : " + kind + " JSC001 : " + d.Message + (minimized && d.Line > 0 ? " (minimized file, line " + d.Line + ", column " + d.Column + ")" : ""));
                }
                if (r.Code == null)
                {
                    data.Size = -1;
                    return data;
                }
                File.WriteAllText(dest, r.Code, new UTF8Encoding(false));
                data.Size = new FileInfo(dest).Length;
                return data;
            }, TypeCacheDays, opt.JsCacheKey);
        }

        static bool Copy(String source, String dest)
        {
            var fs = new FileInfo(source);
            var fd = new FileInfo(dest);
            if (fd.Exists)
            {
                if (fs.Length == fd.Length)
                    if (fs.LastWriteTimeUtc == fd.LastWriteTimeUtc)
                        return false;
            }
            for (int i = 0; ; ++ i)
            {
                try
                {
                    File.Copy(source, dest, true);
                    break;
                }
                catch
                {
                    if (i > 10)
                        throw;
                    Thread.Sleep(100);
                }
            }
            fd = new FileInfo(dest);
            fd.LastWriteTimeUtc = fs.LastWriteTimeUtc;
            return true;
        }

        static async Task<int> ProcessFile(IMessageHost msg, CompressParams opt, String sourceFile, String relSource, String destFolder)
        {
            bool copyOriginal = opt.CopyOriginal;
            bool onlyBetter = opt.OnlyBetter;
            var originalFile = sourceFile;
            var filename = Path.GetFileName(sourceFile);
            var destFilename = Path.Combine(destFolder, filename);
            var srcSize = new FileInfo(sourceFile).Length;
            var key = Path.GetExtension(sourceFile).FastToLower();
            if (!opt.IncludeDocs && IsDoc(filename))
            {
                msg.AddMessage(relSource.ToQuoted() + " skipped (documentation, use -IncludeDocs to include it)", MessageLevels.Debug);
                DeleteOutputs(msg, sourceFile, relSource, destFolder, filename);
                return 0;
            }
            var mime = MimeTypeMap.GetMimeType(key);

            foreach (var typeComp in opt.TypeCompressors)
            {
                if (typeComp.Item2.TryGetValue(key, out var comp))
                {
                    var g = await GetTypeCompressor(sourceFile, key, comp, opt).ConfigureAwait(false);
                    if ((g == null) || (g.Size < 0))
                    {
                        //  Also in the canonical "origin : warning|error code : text" form, so an MSBuild Exec step reports it as a build
                        //  warning (or error with -FailOnTypeError) instead of a console line nobody sees (AS7-13: a shader the minifier
                        //  broke shipped its unprocessed source, and before OWN4-Demo-2 an empty file)
                        var full = Path.GetFullPath(sourceFile);
                        if (opt.FailOnTypeError)
                        {
                            msg.AddMessage(relSource.ToQuoted() + " Failed to type compress!", MessageLevels.Error);
                            Console.Error.WriteLine(full + " : error CMP001 : the type specific step (minify / shader minifier / png) failed (-FailOnTypeError)");
                            return ExitTypeCompressFailed;
                        }
                        msg.AddMessage(relSource.ToQuoted() + " Failed to type compress!", MessageLevels.Warning);
                        Console.Error.WriteLine(full + " : warning CMP001 : the type specific step (minify / shader minifier / png) failed: the original file is compressed and shipped instead");
                    }else
                    {
                        if (typeComp.Item1)
                        {
                            if (Copy(g.Filename, destFilename))
                                msg.AddMessage(relSource.ToQuoted() + " [" + g.SrcSize + " => " + g.Size + "]");
                            sourceFile = destFilename;
                            onlyBetter = true;
                            copyOriginal = false;
                        }
                        else
                        {
                            sourceFile = g.Filename;
                        }
                    }
                    break;
                }
            }
            //  Convert JavaScript to an older version (after minimizing, before compressing)
            if (opt.JsParams != null && (JsExtensions.Contains(key) || (opt.JsInHtml && HtmlExtensions.Contains(key))))
            {
                var g = await GetJsConverted(sourceFile, originalFile, key, opt).ConfigureAwait(false);
                if ((g == null) || (g.Size < 0))
                {
                    var full = Path.GetFullPath(originalFile);
                    if (opt.FailOnTypeError)
                    {
                        msg.AddMessage(relSource.ToQuoted() + " Failed to convert the JavaScript!", MessageLevels.Error);
                        Console.Error.WriteLine(full + " : error CMP002 : the JavaScript conversion (-JsTarget) failed (-FailOnTypeError)");
                        return ExitTypeCompressFailed;
                    }
                    msg.AddMessage(relSource.ToQuoted() + " Failed to convert the JavaScript!", MessageLevels.Warning);
                    Console.Error.WriteLine(full + " : warning CMP002 : the JavaScript conversion (-JsTarget) failed: the unconverted file is compressed and shipped instead");
                }
                else
                    sourceFile = g.Filename;
            }
            var uncompressable = !mime.Item2;
            if (opt.Force)
            {
                uncompressable = false;
            }
            else
            {
                if (ForcedCompression.TryGetValue(key, out var forceComp))
                    uncompressable = !forceComp;
            }

            if (copyOriginal || uncompressable)
            {
                if (!String.Equals(destFolder, Path.GetDirectoryName(sourceFile), StringComparison.OrdinalIgnoreCase))
                {
                    if (Copy(sourceFile, destFilename))
                        msg.AddMessage(relSource.ToQuoted() + " copied");
                }
                if (uncompressable)
                    return 0;
            }
            var methods = opt.CompTypes;
            if (methods.Length <= 0)
                return 0;
            if (opt.OnlyBest)
            {
                CompMeta best = null;
                foreach (var method in methods)
                {
                    var g = await GetComp(sourceFile, method).ConfigureAwait(false);
                    if (g == null)
                    {
                        if (method == null)
                            msg.AddMessage("Failed to get size of original file", MessageLevels.Warning);
                        else
                            msg.AddMessage("Failed to compress file using " + method.Name.ToQuoted(), MessageLevels.Warning);
                        continue;
                    }
                    if (best == null)
                    {
                        best = g;
                        continue;
                    }
                    if (g.Size >= best.Size)
                        continue;
                    best = g;
                }
                if (best == null)
                {
                    msg.AddMessage("Couldn't compress the file using any compression method", MessageLevels.Error);
                    return ExitCompressFailed;
                }
                var destExt = best.Ext ?? Path.GetExtension(best.Filename);
                var destName = filename + destExt;
                if (onlyBetter && (best.Size >= best.SrcSize))
                {
                    msg.AddMessage("Skipped " + (relSource + destExt).ToQuoted() + " since it's larger [" + best.SrcSize + " => " + best.Size + "]", MessageLevels.Debug);
                    return 0;
                }
                var dest = Path.Combine(destFolder, destName);
                if (Copy(best.Filename, dest))
                    msg.AddMessage((relSource + destExt).ToQuoted() + " [" + srcSize + " => " + best.Size + "]");
            }
            else
            {
                foreach (var method in methods)
                {
                    var best = await GetComp(sourceFile, method).ConfigureAwait(false);
                    if (best == null)
                    {
                        if (method == null)
                            msg.AddMessage("Failed to get size of original file", MessageLevels.Warning);
                        else
                            msg.AddMessage("Failed to compress file using " + method.Name.ToQuoted(), MessageLevels.Warning);
                        continue;
                    }
                    var destExt = best.Ext ?? Path.GetExtension(best.Filename);
                    var destName = filename + destExt;
                    if (onlyBetter && (best.Size >= best.SrcSize))
                    {
                        msg.AddMessage("Skipped " + (relSource + destExt).ToQuoted() + " since it's larger [" + best.SrcSize + " => " + best.Size + "]", MessageLevels.Debug);
                        return 0;
                    }
                    var dest = Path.Combine(destFolder, destName);
                    if (Copy(best.Filename, dest))
                        msg.AddMessage((relSource + destExt).ToQuoted() + " [" + srcSize + " => " + best.Size + "]");
                }
            }
            return 0;
        }

        static int Setup(CompressParams opt)
        {
            var hs = new HashSet<ICompType>();
            foreach (var x in opt.Methods.Split(",").Select(x => x.Trim()))
            {
                if ((x.Length == 0) || String.Equals(x, "org", StringComparison.OrdinalIgnoreCase))
                {
                    hs.Add(null);
                    continue;
                }
                var comp = CompManager.GetFromHttp(x);
                if (comp != null)
                    hs.Add(comp);
            }
            //  null is "org" (the original), first (it threw a NullReferenceException when combined with other methods, ex: "org,br")
            opt.CompTypes = hs.OrderBy(x => x?.HttpCode ?? "").ToArray();
            var tc = new List<Tuple<bool, IReadOnlyDictionary<string, TypeCompressor>>>();
            opt.TypeCompressors = tc;
            if (opt.RecompressImages)
                tc.Add(Tuple.Create(true, ImageCompressors));
            if (opt.OptimizeWebFiles)
                tc.Add(Tuple.Create(false, WebCompressors));
            if (opt.OptimizeShaders)
                tc.Add(Tuple.Create(false, ShadersCompressors));
            //  JavaScript conversion
            if (!String.IsNullOrWhiteSpace(opt.JsTarget))
            {
                var jp = new JsConverterParams
                {
                    Target = opt.JsTarget,
                    Include = opt.JsInclude,
                    Exclude = opt.JsExclude,
                    Indent = 0,
                    Minify = true,
                    Comments = JsComments.None,
                    BuiltIns = JsBuiltIns.Polyfill,
                };
                try
                {
                    JsConverter.GetFeatures(jp, out _);
                }
                catch (ArgumentException ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("Invalid JsTarget / JsInclude / JsExclude: " + ex.Message);
                    Console.ResetColor();
                    return FilesToFolderTool.ExitInvalidArguments;
                }
                opt.JsParams = jp;
                //  The key is part of a file name: a (stable) hash of the converter version and the options
                var keyText = String.Join("|", JsConverter.Version, jp.Target, jp.Include, jp.Exclude, Version);
                opt.JsCacheKey = "_" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(keyText)), 0, 8);
            }
            return 0;
        }

        static Task<int> Main(string[] args)
        {
            CompDeflateNET.Register();
            CompBrotliNET.Register();
            CompGZipNET.Register();
            CompBrotliNativeNET.Register();
            CompZstdSharp.Register();

#if DEBUG
            return FilesToFolderTool.OnFilesAsync<CompressParams>(args, ProcessFile, Setup);
#else//DEBUG
            return FilesToFolderTool.OnFilesParallelAsync<CompressParams>(args, ProcessFile, Setup);
#endif//DEBUG
        }



    }

}


