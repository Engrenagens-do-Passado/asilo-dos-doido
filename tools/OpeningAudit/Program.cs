using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using helengine.demake.unreal3;

namespace OpeningAudit;

public sealed record Options(string Selection, string ConfigEncoding, string ConfigRelativePath,
    string PackageRelativeRoot, int ExpectedVersion, int ExpectedLicensee,
    string[] CandidateClassPrefixes, string[] ExcludedPathMarkers);
public sealed record Selection(string EntryPackage, string[] AreaPackages, int SourceLine);
public sealed record Identity(int Id, string Class, string Name, string ObjectPath, string Sha256);
public sealed record Dependency(string Package, string[] Candidates, string Status);
public sealed record PackageResult(string File, string Status, string? Error, string? Sha256,
    string? Version, int Imports, int Exports, Identity[] EventCandidates, Dependency[] Dependencies);
public sealed record Report(string Schema, string Installation, string Selection, string ConfigFile,
    string ConfigSha256, string ConfigEncoding, int ConfigLine, string EntryPackage, string[] DeclaredAreas,
    string HarnessAssemblySha256, string[] ExcludedPackages, PackageResult[] Packages, string[] Limits);

public static partial class Program {
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy=JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive=true, WriteIndented=true };
    static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static Selection ParseSelection(string text,string selection) {
        var matches=new List<Selection>();
        var lines=text.Replace("\r","").Split('\n');
        for(int i=0;i<lines.Length;i++) {
            var line=lines[i].Trim();
            if(line.StartsWith(';')||!line.TrimStart('+').StartsWith("DebugLevelStarts=",StringComparison.OrdinalIgnoreCase))continue;
            var fields=Regex.Matches(line,"(?<key>[A-Za-z]+)=\"(?<value>[^\"]*)\"").ToDictionary(x=>x.Groups["key"].Value,x=>x.Groups["value"].Value,StringComparer.OrdinalIgnoreCase);
            if(!fields.TryGetValue("Name",out var name)||name!=selection)continue;
            if(!fields.TryGetValue("LevelNames",out var command))throw new InvalidDataException("Selection has no LevelNames.");
            var start=Regex.Match(command,@"^start\s+(?<entry>[A-Za-z0-9_]+)(?<query>\?.*)?$",RegexOptions.IgnoreCase);
            if(!start.Success)throw new InvalidDataException("Selection is not an explicit start command.");
            var area=Regex.Match(start.Groups["query"].Value,@"(?:^|\?)Area=(?<names>[^?]*)",RegexOptions.IgnoreCase);
            if(!area.Success)throw new InvalidDataException("Selection has no Area parameter.");
            var names=area.Groups["names"].Value.Split(',',StringSplitOptions.TrimEntries);
            if(names.Length==0||names.Any(x=>!Regex.IsMatch(x,@"^[A-Za-z0-9_]+$")))throw new InvalidDataException("Unsafe or empty area name.");
            matches.Add(new(start.Groups["entry"].Value,names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),i+1));
        }
        return matches.Count==1?matches[0]:throw new InvalidDataException($"Expected one {selection} selection, found {matches.Count}.");
    }
    public static string Under(string root,string relative) {
        var fullRoot=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        var full=Path.GetFullPath(Path.Combine(fullRoot,relative));
        if(!full.StartsWith(fullRoot,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Path escapes installation root.");
        return full;
    }
    public static bool IsExcluded(string relative,Options options)=>relative.Replace('\\','/').Split('/').Any(segment=>options.ExcludedPathMarkers.Any(marker=>
        segment.Equals(marker,StringComparison.OrdinalIgnoreCase)||Path.GetFileNameWithoutExtension(segment).EndsWith("_"+marker,StringComparison.OrdinalIgnoreCase)));
    public static PackageResult ReadPackage(string file,string relative,Options options,Dictionary<string,string[]> lookup) {
        string? sourceHash=null,sourceVersion=null;
        try {
            var bytes=File.ReadAllBytes(file);
            sourceHash=Hash(bytes);
            var version=PackageVersion.Read(bytes);
            sourceVersion=version.ToString();
            if(version.Version!=options.ExpectedVersion||version.Licensee!=options.ExpectedLicensee||version.BigEndian)
                throw new InvalidDataException("Unexpected package variant: "+version);
            var table=PackageTable.Open(relative,bytes);
            var events=table.Exports.Where(e=>options.CandidateClassPrefixes.Any(p=>e.Kind.StartsWith(p,StringComparison.Ordinal)))
                .Select(e=>new Identity(e.Id,e.Kind,e.Name,table.ObjectPath(e.Id),e.Sha256)).ToArray();
            var dependencies=table.Imports.Where(i=>i.Parent==0&&i.Kind=="Package").Select(i=>i.Name).Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase).Select(name=> {
                    var candidates=lookup.GetValueOrDefault(name)??[];
                    return new Dependency(name,candidates,candidates.Length switch {0=>"not-found-in-package-root",1=>"candidate-file-only",_=>"ambiguous"});
                }).ToArray();
            return new(relative,"tables-read",null,table.Sha256,version.ToString(),table.Imports.Length,table.Exports.Length,events,dependencies);
        } catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException) {
            return new(relative,"read-error",e.Message,sourceHash,sourceVersion,0,0,[],[]);
        }
    }
    public static Report Audit(string root,Options options) {
        if(options.ExpectedVersion!=576||options.ExpectedLicensee!=21)throw new InvalidDataException("This consumer requires the reviewed PC 576/21 profile.");
        if(options.ConfigEncoding!="latin1")throw new InvalidDataException("Only explicitly selected latin1 config is supported.");
        var config=Under(root,options.ConfigRelativePath);var bytes=File.ReadAllBytes(config);
        var selection=ParseSelection(Encoding.Latin1.GetString(bytes),options.Selection);
        var packageRoot=Under(root,options.PackageRelativeRoot);
        var all=Directory.EnumerateFiles(packageRoot,"*",SearchOption.AllDirectories)
            .Where(f=>new[]{".umap",".upk",".u"}.Contains(Path.GetExtension(f),StringComparer.OrdinalIgnoreCase))
            .Select(f=>Path.GetRelativePath(packageRoot,f).Replace('\\','/')).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var excluded=all.Where(f=>IsExcluded(f,options)).ToArray();
        var lookup=all.Where(f=>!IsExcluded(f,options)).GroupBy(f=>Path.GetFileNameWithoutExtension(f),StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,g=>g.ToArray(),StringComparer.OrdinalIgnoreCase);
        var selected=new[]{selection.EntryPackage}.Concat(selection.AreaPackages).Distinct(StringComparer.OrdinalIgnoreCase);
        var results=new List<PackageResult>();
        foreach(var name in selected) {
            var candidates=lookup.GetValueOrDefault(name)??[];
            if(candidates.Length!=1) {
                results.Add(new(name,candidates.Length==0?"not-found":"ambiguous","Selection requires exactly one matching package.",null,null,0,0,[],[]));continue;
            }
            results.Add(ReadPackage(Under(packageRoot,candidates[0]),candidates[0],options,lookup));
        }
        return new("opening-audit-v1",Path.GetFullPath(root),options.Selection,config,Hash(bytes),options.ConfigEncoding,selection.SourceLine,
            selection.EntryPackage,selection.AreaPackages,Hash(File.ReadAllBytes(typeof(PackageTable).Assembly.Location)),excluded,results.ToArray(),[
                "Declared new-game areas are not an ordered route or a measured ten-minute interval.",
                "Event candidates are table identities, not decoded Kismet connections or executed actions.",
                "Dependencies are top-level Package imports, not the full dependency graph or a streaming schedule.",
                "Dependency file candidates are not content-validated by this operation.",
                "No properties offset, cinematic duration, geometry, audio or gameplay is inferred.",
                "Excluded backup/archive markers are review aids; an unmarked backup can still require human review."
            ]);
    }
    public static int Main(string[] args) {
        try {
            if(args is ["self-test"])return SelfTest();
            if(args is ["summary",var reportFile]) {
                var summary=JsonSerializer.Deserialize<Report>(File.ReadAllText(reportFile),Json)??throw new InvalidDataException("Missing report.");
                if(summary.Schema!="opening-audit-v1")throw new InvalidDataException("Unsupported report schema.");
                Console.WriteLine($"selection={summary.Selection} configLine={summary.ConfigLine} entry={summary.EntryPackage} areas={string.Join(',',summary.DeclaredAreas)}");
                foreach(var package in summary.Packages)Console.WriteLine($"{package.File} status={package.Status} exports={package.Exports} eventCandidates={package.EventCandidates.Length} packageImports={package.Dependencies.Length}");
                foreach(var group in summary.Packages.SelectMany(p=>p.Dependencies).GroupBy(d=>d.Status))Console.WriteLine($"dependency-status={group.Key} occurrences={group.Count()}");
                return summary.Packages.Any(p=>p.Status!="tables-read")?2:0;
            }
            if(args.Length!=6||args[0]!="--installation"||args[2]!="--settings"||args[4]!="--output") {
                Console.Error.WriteLine("OpeningAudit --installation <root> --settings <json> --output <new private report.json> | self-test");return 1;
            }
            if(File.Exists(args[5]))throw new IOException("Output already exists; use a new report path.");
            var options=JsonSerializer.Deserialize<Options>(File.ReadAllText(args[3]),Json)??throw new InvalidDataException("Missing settings.");
            var report=Audit(args[1],options);
            using(var output=new FileStream(args[5],FileMode.CreateNew))JsonSerializer.Serialize(output,report,Json);
            var failures=report.Packages.Count(p=>p.Status!="tables-read");
            Console.WriteLine($"OPENING selected={report.Packages.Length} tables={report.Packages.Length-failures} events={report.Packages.Sum(p=>p.EventCandidates.Length)} failures={failures} excluded={report.ExcludedPackages.Length} report={Path.GetFullPath(args[5])}");
            return failures>0?2:0;
        } catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException) {
            Console.Error.WriteLine(e.Message);return 1;
        }
    }
}
