using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MaxTool.App.Native;

public sealed class GameArtworkService
{
	public const string VirtualHost = "artwork.maxtool.local";

	private const string AssetBase = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/";

	private const int MaxImageBytes = 12582912;

	private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(8.0);

	private static readonly HttpClient Http = CreateClient();

	private readonly string _artworkDir;

	public string ArtworkDirectory => _artworkDir;

	public GameArtworkService(string appDataRoot)
	{
		_artworkDir = Path.Combine(appDataRoot, "artwork");
		try
		{
			Directory.CreateDirectory(_artworkDir);
		}
		catch
		{
		}
	}

	public static string CoverUrlForFile(string fileName)
	{
		return "https://artwork.maxtool.local/" + Uri.EscapeDataString(fileName);
	}

	public static string SanitizeId(string gameId)
	{
		string text = new string(gameId.Select((char ch) => (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_') ? ch : '_').ToArray()).Trim('_');
		if (!string.IsNullOrWhiteSpace(text))
		{
			return text;
		}
		return "game";
	}

	public async Task<(bool Ok, string Message, List<ArtworkCandidate> Items)> SearchAsync(string keyword, CancellationToken ct = default(CancellationToken))
	{
		string text = (keyword ?? string.Empty).Trim();
		if (text.Length == 0)
		{
			return (Ok: false, Message: "搜索关键词为空", Items: new List<ArtworkCandidate>());
		}
		try
		{
			using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			timeoutCts.CancelAfter(SearchTimeout);
			string requestUri = "https://store.steampowered.com/api/storesearch/?term=" + Uri.EscapeDataString(text) + "&l=schinese&cc=CN";
			using HttpResponseMessage response = await Http.GetAsync(requestUri, timeoutCts.Token).ConfigureAwait(continueOnCapturedContext: false);
			if (!response.IsSuccessStatusCode)
			{
				return (Ok: false, Message: $"Steam 商店返回 HTTP {response.StatusCode}", Items: new List<ArtworkCandidate>());
			}
			Stream stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(continueOnCapturedContext: false);
			(bool Ok, string Message, List<ArtworkCandidate> Items) result;
			try
			{
				CancellationToken token = timeoutCts.Token;
				using JsonDocument doc = await JsonDocument.ParseAsync(stream, default(JsonDocumentOptions), token).ConfigureAwait(continueOnCapturedContext: false);
				if (!doc.RootElement.TryGetProperty("items", out var value) || value.ValueKind != JsonValueKind.Array)
				{
					result = (Ok: false, Message: "Steam 商店没有返回候选项", Items: new List<ArtworkCandidate>());
				}
				else
				{
					List<ArtworkCandidate> list = new List<ArtworkCandidate>();
					foreach (JsonElement item in value.EnumerateArray())
					{
						if (!item.TryGetProperty("id", out var value2) || !item.TryGetProperty("name", out var value3))
						{
							continue;
						}
						int num = ((value2.ValueKind == JsonValueKind.Number) ? value2.GetInt32() : 0);
						if (num > 0)
						{
							string title = value3.GetString() ?? string.Empty;
							JsonElement value4;
							string? thumbUrl = (item.TryGetProperty("tiny_image", out value4) ? value4.GetString() : null);
							list.Add(new ArtworkCandidate
							{
								AppId = num,
								Title = title,
								CoverUrl = string.Empty,
								ThumbUrl = thumbUrl
							});
							if (list.Count >= 12)
							{
								break;
							}
						}
					}
					await EnrichCoversAsync(list, ct).ConfigureAwait(continueOnCapturedContext: false);
					list.RemoveAll((ArtworkCandidate item) => string.IsNullOrEmpty(item.CoverUrl));
					result = (Ok: true, Message: (list.Count == 0) ? "没有搜到可用的封面" : $"找到 {list.Count} 个候选", Items: list);
				}
			}
			finally
			{
				if (stream != null)
				{
					await stream.DisposeAsync();
				}
			}
			return result;
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			return (Ok: false, Message: "Steam 商店搜索超时（检查网络）", Items: new List<ArtworkCandidate>());
		}
		catch (Exception ex2)
		{
			return (Ok: false, Message: "搜索失败：" + ex2.Message, Items: new List<ArtworkCandidate>());
		}
	}

	private async Task EnrichCoversAsync(List<ArtworkCandidate> candidates, CancellationToken ct)
	{
		if (candidates.Count == 0)
		{
			return;
		}
		try
		{
			using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			timeoutCts.CancelAfter(SearchTimeout);
			string stringToEscape = JsonSerializer.Serialize(new
			{
				ids = candidates.Select((ArtworkCandidate c) => new
				{
					appid = c.AppId
				}).ToArray(),
				context = new
				{
					language = "schinese",
					country_code = "CN"
				},
				data_request = new
				{
					include_assets = true
				}
			});
			string requestUri = "https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(stringToEscape);
			using HttpResponseMessage response = await Http.GetAsync(requestUri, timeoutCts.Token).ConfigureAwait(continueOnCapturedContext: false);
			if (!response.IsSuccessStatusCode)
			{
				return;
			}
			Stream stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(continueOnCapturedContext: false);
			try
			{
				CancellationToken token = timeoutCts.Token;
				using JsonDocument jsonDocument = await JsonDocument.ParseAsync(stream, default(JsonDocumentOptions), token).ConfigureAwait(continueOnCapturedContext: false);
				if (!jsonDocument.RootElement.TryGetProperty("response", out var value) || !value.TryGetProperty("store_items", out var value2) || value2.ValueKind != JsonValueKind.Array)
				{
					return;
				}
				Dictionary<int, string> dictionary = new Dictionary<int, string>();
				foreach (JsonElement item in value2.EnumerateArray())
				{
					if (item.TryGetProperty("appid", out var value3) && value3.ValueKind == JsonValueKind.Number && item.TryGetProperty("assets", out var value4) && value4.ValueKind == JsonValueKind.Object)
					{
						string? text = PickBestAsset(value4);
						if (!string.IsNullOrEmpty(text))
						{
							dictionary[value3.GetInt32()] = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/" + value3.GetInt32() + "/" + text;
						}
					}
				}
				foreach (ArtworkCandidate candidate in candidates)
				{
					if (dictionary.TryGetValue(candidate.AppId, out var value5))
					{
						candidate.CoverUrl = value5;
					}
				}
			}
			finally
			{
				if (stream != null)
				{
					await stream.DisposeAsync();
				}
			}
		}
		catch
		{
		}
	}

	private static string? PickBestAsset(JsonElement assets)
	{
		string[] array = new string[5] { "library_capsule_2x", "library_capsule", "header_2x", "main_capsule_2x", "main_capsule" };
		foreach (string propertyName in array)
		{
			if (assets.TryGetProperty(propertyName, out var value))
			{
				string? @string = value.GetString();
				if (!string.IsNullOrWhiteSpace(@string) && @string.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
				{
					return @string;
				}
			}
		}
		return null;
	}

	private bool TryCopySteamLocalPoster(int appId, out string message)
	{
		message = string.Empty;
		string? text = ResolveSteamRoot();
		if (string.IsNullOrEmpty(text))
		{
			return false;
		}
		string text2 = Path.Combine(text, "appcache", "librarycache", appId.ToString(), "library_600x900.jpg");
		if (!File.Exists(text2))
		{
			return false;
		}
		try
		{
			string path = "steam_" + appId + ".jpg";
			DeleteOtherExtFiles("steam_" + appId, ".jpg");
			File.Copy(text2, Path.Combine(_artworkDir, path), overwrite: true);
			message = "已用本机 Steam 缓存的原图";
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static string? ResolveSteamRoot()
	{
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Valve\\Steam");
			string? text = registryKey?.GetValue("SteamPath") as string;
			if (!string.IsNullOrWhiteSpace(text) && Directory.Exists(text))
			{
				return text;
			}
		}
		catch
		{
		}
		string[] array = new string[4] { "C", "D", "E", "F" };
		for (int i = 0; i < array.Length; i++)
		{
			string text2 = array[i] + ":\\Program Files (x86)\\Steam";
			if (Directory.Exists(text2))
			{
				return text2;
			}
		}
		return null;
	}

	private static bool TryGetSteamAppId(string gameId, out int appId)
	{
		appId = 0;
		if (gameId.StartsWith("steam:", StringComparison.OrdinalIgnoreCase) && int.TryParse(gameId.Substring("steam:".Length), out appId))
		{
			return appId > 0;
		}
		return false;
	}

	public async Task<(bool Ok, string Message, string? FileName)> DownloadAsync(string gameId, string remoteUrl, CancellationToken ct = default(CancellationToken))
	{
		if (!Uri.TryCreate(remoteUrl, UriKind.Absolute, out Uri? result) || (result.Scheme != Uri.UriSchemeHttps && result.Scheme != Uri.UriSchemeHttp))
		{
			return (Ok: false, Message: "封面地址不合法", FileName: null);
		}
		try
		{
			using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			timeoutCts.CancelAfter(TimeSpan.FromSeconds(20.0));
			using HttpResponseMessage response = await Http.GetAsync(result, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(continueOnCapturedContext: false);
			if (!response.IsSuccessStatusCode)
			{
				return (Ok: false, Message: $"下载失败：HTTP {response.StatusCode}", FileName: null);
			}
			string mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
			if (!mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
			{
				return (Ok: false, Message: "下载到的不是图片（" + mediaType + "）", FileName: null);
			}
			const int limit=12*1024*1024;
            if (response.Content.Headers.ContentLength > limit) return (false,"封面超过 12 MB",null);
            await using var input=await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            using var buffer=new MemoryStream();
            var chunk=new byte[65536];
            int got;
            while ((got=await input.ReadAsync(chunk.AsMemory(),timeoutCts.Token).ConfigureAwait(false))!=0)
            {
                if (buffer.Length+got>limit) return (false,"封面超过 12 MB",null);
                buffer.Write(chunk,0,got);
            }
            byte[] bytes=buffer.ToArray();
			if (bytes.Length == 0 || bytes.Length > 12582912)
			{
				return (Ok: false, Message: $"图片大小异常（{bytes.Length} 字节）", FileName: null);
			}
			string text = mediaType.ToLowerInvariant();
			string text2 = ((text == "image/png") ? ".png" : ((!(text == "image/webp")) ? ".jpg" : ".webp"));
			string fileName = SanitizeId(gameId) + text2;
			string path = Path.Combine(_artworkDir, fileName);
			string pending=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                await File.WriteAllBytesAsync(pending,bytes,timeoutCts.Token).ConfigureAwait(false);
                File.Move(pending,path,true);
            }
            finally { if(File.Exists(pending)) File.Delete(pending); }
            DeleteOtherExtFiles(SanitizeId(gameId),text2);
			return (Ok: true, Message: $"已缓存 {bytes.Length / 1024} KB 封面", FileName: fileName);
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			return (Ok: false, Message: "下载超时（检查网络）", FileName: null);
		}
		catch (Exception ex2)
		{
			return (Ok: false, Message: "下载失败：" + ex2.Message, FileName: null);
		}
	}

	public (bool Ok, string Message, string? FileName) ImportLocalFile(string gameId, string sourcePath)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
			{
				return (Ok: false, Message: "文件不存在", FileName: null);
			}
			string text = Path.GetExtension(sourcePath).ToLowerInvariant();
			bool flag;
			switch (text)
			{
			case ".jpg":
			case ".jpeg":
			case ".png":
			case ".webp":
			case ".bmp":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (!flag)
			{
				return (Ok: false, Message: "只支持 jpg / png / webp / bmp", FileName: null);
			}
			FileInfo fileInfo = new FileInfo(sourcePath);
			if (fileInfo.Length == 0L || fileInfo.Length > 12582912)
			{
				return (Ok: false, Message: $"图片大小异常（{fileInfo.Length} 字节）", FileName: null);
			}
			string text2 = SanitizeId(gameId) + ((text == ".jpeg") ? ".jpg" : text);
			DeleteOtherExtFiles(SanitizeId(gameId), Path.GetExtension(text2));
			File.Copy(sourcePath, Path.Combine(_artworkDir, text2), overwrite: true);
			return (Ok: true, Message: "已使用本地图片", FileName: text2);
		}
		catch (Exception ex)
		{
			return (Ok: false, Message: "导入失败：" + ex.Message, FileName: null);
		}
	}

	public bool FileExists(string fileName)
	{
		if (!string.IsNullOrWhiteSpace(fileName))
		{
			return File.Exists(Path.Combine(_artworkDir, Path.GetFileName(fileName)));
		}
		return false;
	}

	public void DeleteCached(string fileName)
	{
		try
		{
			if (!string.IsNullOrWhiteSpace(fileName))
			{
				string path = Path.Combine(_artworkDir, Path.GetFileName(fileName));
				if (File.Exists(path))
				{
					File.Delete(path);
				}
			}
		}
		catch
		{
		}
	}

	private void DeleteOtherExtFiles(string baseName, string keepExt)
	{
		string[] array = new string[4] { ".jpg", ".png", ".webp", ".bmp" };
		foreach (string text in array)
		{
			if (string.Equals(text, keepExt, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			try
			{
				string path = Path.Combine(_artworkDir, baseName + text);
				if (File.Exists(path))
				{
					File.Delete(path);
				}
			}
			catch
			{
			}
		}
	}

	private static HttpClient CreateClient()
	{
		HttpClient httpClient = new HttpClient(new SocketsHttpHandler
		{
			AutomaticDecompression = DecompressionMethods.All,
			ConnectTimeout = TimeSpan.FromSeconds(6.0)
		});
		httpClient.Timeout = Timeout.InfiniteTimeSpan;
		httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) MaxTool/0.3.0");
		return httpClient;
	}
}
