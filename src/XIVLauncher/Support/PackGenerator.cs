using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using XIVLauncher.Common;
using XIVLauncher.Services;
using ZipArchive = System.IO.Compression.ZipArchive;

namespace XIVLauncher.Support
{
    public static class PackGenerator
    {
        public static async Task<string> SavePackAsync()
        {
            var outFile = new FileInfo(Path.Combine(Paths.RoamingPath, $"trouble-{DateTime.Now:yyyyMMddhhmmss}.tspack"));
            var troubleshootingJson = await Troubleshooting.GetTroubleshootingJsonAsync().ConfigureAwait(false);
            using var archive = ZipFile.Open(outFile.FullName, ZipArchiveMode.Create);

            var troubleBytes = Encoding.UTF8.GetBytes(troubleshootingJson);
            var troubleEntry = archive.CreateEntry("trouble.json").Open();
            troubleEntry.Write(troubleBytes, 0, troubleBytes.Length);
            troubleEntry.Close();

            var xlLogFile = new FileInfo(Path.Combine(Paths.RoamingPath, "output.log"));
            var patcherLogFile = new FileInfo(Path.Combine(Paths.RoamingPath, "patcher.log"));
            var dalamudLogFile = new FileInfo(Path.Combine(Paths.RoamingPath, "dalamud.log"));
            var dalamudInjectorLogFile = new FileInfo(Path.Combine(Paths.RoamingPath, "dalamud.injector.log"));
            var dalamudBootLogFile = new FileInfo(Path.Combine(Paths.RoamingPath, "dalamud.boot.log"));  
            var ariaLogFile = new FileInfo(Path.Combine(Paths.RoamingPath, "aria.log"));
            var argReaderLogFile = new FileInfo(Path.Combine(Paths.RoamingPath, "argReader.log"));

            AddIfExist(xlLogFile, archive);
            AddIfExist(patcherLogFile, archive);
            AddIfExist(dalamudLogFile, archive);
            AddIfExist(dalamudInjectorLogFile, archive);
            AddIfExist(dalamudBootLogFile, archive);
            AddIfExist(ariaLogFile, archive);
            AddIfExist(argReaderLogFile, archive);

            return outFile.FullName;
        }

        private static void AddIfExist(FileInfo file, ZipArchive zip)
        {
            if (file.Exists)
            {
                using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var entry = zip.CreateEntry(file.Name);
                using var entryStream = entry.Open();
                stream.CopyTo(entryStream);
                //zip.CreateEntryFromFile(file.FullName, file.Name);
            }
        }

        public static async Task PackAndShowMessageAsync(IDialogService dialogService = null, IShellService shellService = null)
        {
            var packFullName = await SavePackAsync().ConfigureAwait(false);
            (shellService ?? AppServices.Shell).RevealFile(Path.GetFullPath(packFullName));
            var message = $"日志文件已打包: {packFullName}";
            (dialogService ?? AppServices.Dialog).Show(message, "Troubleshooting", DialogButtons.OK, DialogIcon.Information, showHelpLinks: false, showDiscordLink: false);
        }
    }
}
