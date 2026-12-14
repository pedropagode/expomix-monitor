using BambuMonitor.Models;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace BambuMonitor.Services;

public sealed partial class JobAnalysisService
{
    static readonly SemaphoreSlim PreviewSlots=new(2);
    static readonly Dictionary<string,DateTime> Retry=new();
    internal static string? Nearest(DateTime stamp,IEnumerable<(string Path,DateTime Time)> photos) =>
        photos.Select(x=>(x.Path,Gap:(stamp-x.Time).Duration())).Where(x=>x.Gap<=TimeSpan.FromMinutes(10))
        .OrderBy(x=>x.Gap).ThenBy(x=>x.Path).Select(x=>x.Path).FirstOrDefault();

    internal async Task<string?> PreviewFor(PrintJobRecord job,GcodeAnalysis? a,PrinterModel? p)
    {
        if(a==null||a.PrinterId!=job.PrinterId||(!string.IsNullOrEmpty(a.JobId)&&a.JobId!=job.Id))return null;
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{job.PrinterId}|{job.Id}|{a.LocalFilePath}")));
        var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BambuMonitor","Previews");
        Directory.CreateDirectory(dir);
        var photo=Path.Combine(dir,key+".jpg");
        var fallback=Path.Combine(dir,key+".png");
        await PreviewSlots.WaitAsync().ConfigureAwait(false);
        try
        {
            if(File.Exists(photo))return photo;
            bool query;
            lock(Retry)
            {
                query=Retry.GetValueOrDefault(key)<DateTime.UtcNow;
                if(query)Retry[key]=DateTime.UtcNow.AddMinutes(30);
            }
            if(query && p!=null && p.Id==job.PrinterId && !string.IsNullOrEmpty(p.EncryptedAccessCode))
            {
                var tmp=photo+".part";
                try
                {
                    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
                    var ct=timeout.Token;
                    var code=_secrets.Unprotect(p.EncryptedAccessCode);
                    var remote=await FindRemoteFileAsync(p.IpAddress,code,job.JobName,a.FileName,ct);
                    if(remote!=null)
                    {
                        using var ftp=new ImplicitFtpsClient(p.IpAddress);
                        await ftp.ConnectAsync("bblp",code,ct);
                        var stamp=await ftp.Modified(remote,ct);
                        if(stamp.HasValue && (stamp.Value-job.StartedAt.ToUniversalTime()).Duration()<TimeSpan.FromHours(2))
                        {
                            var photos=new List<(string,DateTime)>();
                            foreach(var folder in new[]{"/"+Path.GetDirectoryName(remote)?.Trim('/','\\'),"/cache","/model","/timelapse","/image","/"}.Distinct())
                            {
                                List<string> names;
                                try {names=await ftp.ListAsync(folder,ct);} catch(IOException){continue;}
                                foreach(var name in names.Select(Path.GetFileName).OfType<string>().Where(n=>!n.Any(char.IsControl)&&
                                    Path.GetExtension(n).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png"))
                                {
                                    var path=folder.TrimEnd('/')+"/"+name;
                                    if(await ftp.Modified(path,ct) is DateTime time)photos.Add((path,time));
                                }
                            }
                            if(Nearest(stamp.Value,photos) is string best)
                            {
                                await ftp.DownloadAsync(best,tmp,ct);
                                if(new FileInfo(tmp).Length is >0 and <20000000)
                                {
                                    File.Move(tmp,photo,true);
                                    return photo;
                                }
                            }
                        }
                    }
                }
                catch(Exception ex){_logger.Warn("Preview",ex.Message);}
                finally {if(File.Exists(tmp))File.Delete(tmp);}
            }
            if(File.Exists(a.PreviewImagePath))return a.PreviewImagePath;
            if(File.Exists(fallback))return fallback;
            if(!File.Exists(a.LocalFilePath)||!a.LocalFilePath.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase))return null;
            using var zip=ZipFile.OpenRead(a.LocalFilePath);
            var embedded=zip.Entries.Where(x=>x.Length is >0 and <20000000 && Path.GetExtension(x.Name).ToLowerInvariant() is ".png" or ".jpeg" or ".jpg")
                .OrderByDescending(x=>x.Name.StartsWith("plate_",StringComparison.OrdinalIgnoreCase)).ThenByDescending(x=>x.Length).FirstOrDefault();
            if(embedded!=null){embedded.ExtractToFile(fallback,true);return fallback;}
            var exe=Path.Combine(AppContext.BaseDirectory,"3mfthumb.exe");
            if(File.Exists(exe))
            {
                using var proc=Process.Start(new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,ArgumentList={"-r",a.LocalFilePath,fallback}});
                if(proc!=null)
                {
                    try{await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));}
                    catch(TimeoutException){proc.Kill();throw;}
                    if(proc.ExitCode==0 && File.Exists(fallback))return fallback;
                }
            }
            return null;
        }
        finally{PreviewSlots.Release();}
    }
}
