#:project ../src/OpenMega.Core/OpenMega.Core.csproj
// Builds Open-Mega's own game lists (src/OpenMega.Core/GameLists/*.tsv.gz) from RetroArch's
// database files (database\rdb\*.rdb, from libretro-database). Run:
//   dotnet run tools/MakeGameLists.cs -- "<RetroArch>\database\rdb"
// Each line: name<TAB>year<TAB>game code<TAB>CRC-32 (blank when not known).
using System.IO.Compression;
using System.Text;
using OpenMega.Core.Artwork;

var rdbDir = args.Length > 0 ? args[0] : @"F:\OpenMega\Data\Emulators\RetroArch\database\rdb";
var outDir = Path.GetFullPath(Path.Combine(AppContext.GetData("EntryPointFileDirectoryPath") as string ?? ".", "..", "src", "OpenMega.Core", "GameLists"));
Directory.CreateDirectory(outDir);
var lists = GameArt.Repositories.Values.Select(r => r.Replace('_', ' ')).Append("Nintendo - Game Boy Color").Distinct();
foreach (var list in lists)
{
    var rdb = Path.Combine(rdbDir, list + ".rdb");
    if (!File.Exists(rdb)) { Console.WriteLine($"missing: {list}"); continue; }
    var sb = new StringBuilder();
    var rows = 0;
    foreach (var e in GameDatabase.ReadRdb(rdb))
    {
        sb.Append(e.Name.Replace('\t', ' ')).Append('\t').Append(e.Year > 0 ? e.Year.ToString() : "").Append('\t')
          .Append(e.Serial?.Replace('\t', ' ') ?? "").Append('\t').Append(e.Crc ?? "").Append('\n');
        rows++;
    }
    var target = Path.Combine(outDir, list + ".tsv.gz");
    using (var gz = new GZipStream(File.Create(target), CompressionLevel.SmallestSize))
        gz.Write(Encoding.UTF8.GetBytes(sb.ToString()));
    Console.WriteLine($"{list}: {rows} games, {new FileInfo(target).Length / 1024} KB");
}
