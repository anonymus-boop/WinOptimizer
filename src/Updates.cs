using System;
using System.Net;
using System.Text.RegularExpressions;

public static class Updates
{
    public const string Page = "https://github.com/anonymus-boop/WinOptimizer/releases/latest";

    // The newer version on GitHub; null = this is the newest, or GitHub can't be reached.
    public static Version Find()
    {
        try
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;   // TLS 1.2, which this .NET does not use by itself
            var request = (HttpWebRequest)WebRequest.Create(Page);
            request.Method = "HEAD";
            request.AllowAutoRedirect = false;   // GitHub answers with the address of the newest release
            request.Timeout = 10000;
            request.UserAgent = "WinOptimizer";
            using (var response = request.GetResponse()) return Newer(response.Headers["Location"], typeof(Updates).Assembly.GetName().Version);
        }
        catch (Exception) { return null; }   // only a notice: any failure just means "no update"
    }

    public static Version Newer(string address, Version mine)
    {
        var m = Regex.Match(address ?? "", @"/tag/v(\d+\.\d+\.\d+)$");
        return m.Success && new Version(m.Groups[1].Value + ".0") > mine ? new Version(m.Groups[1].Value) : null;
    }
}
