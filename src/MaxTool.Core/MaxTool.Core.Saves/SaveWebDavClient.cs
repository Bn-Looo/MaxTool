using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace MaxTool.Core.Saves;

public sealed class SaveWebDavClient : IDisposable
{
	private readonly HttpClient _http;

	private readonly string _baseUrl;

	private readonly string _authHeader;

	public SaveWebDavClient(string endpoint, string user, string password)
	{
		string text = (endpoint ?? string.Empty).Trim();
		if (!text.EndsWith('/'))
		{
			text += "/";
		}
		_baseUrl = text;
		_authHeader = Convert.ToBase64String(Encoding.UTF8.GetBytes((user ?? string.Empty) + ":" + (password ?? string.Empty)));
		_http = new HttpClient(new HttpClientHandler
		{
			AutomaticDecompression = (DecompressionMethods.GZip | DecompressionMethods.Deflate),
			AllowAutoRedirect = true
		})
		{
			Timeout = TimeSpan.FromSeconds(60.0)
		};
		_http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", _authHeader);
		_http.DefaultRequestHeaders.UserAgent.ParseAdd("MaxTool/0.5.6");
	}

	private string BuildUrl(string relativePath, bool asDirectory = false)
	{
		string text = (relativePath ?? string.Empty).Trim().Trim('/');
		if (text.Length == 0)
		{
			return _baseUrl;
		}
		StringBuilder stringBuilder = new StringBuilder(_baseUrl);
		string[] array = text.Split('/', StringSplitOptions.RemoveEmptyEntries);
		for (int i = 0; i < array.Length; i++)
		{
			stringBuilder.Append(Uri.EscapeDataString(array[i]));
			if (i < array.Length - 1 || asDirectory)
			{
				stringBuilder.Append('/');
			}
		}
		return stringBuilder.ToString();
	}

	public async Task<(bool Ok, string Message)> ProbeAsync(CancellationToken ct = default(CancellationToken))
	{
		try
		{
			using HttpRequestMessage req = new HttpRequestMessage(new HttpMethod("PROPFIND"), _baseUrl);
			req.Headers.Add("Depth", "0");
			req.Content = new StringContent("<?xml version=\"1.0\" encoding=\"utf-8\"?><D:propfind xmlns:D=\"DAV:\"><D:prop><D:resourcetype/></D:prop></D:propfind>", Encoding.UTF8, "application/xml");
			using HttpResponseMessage httpResponseMessage = await _http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (httpResponseMessage.StatusCode == HttpStatusCode.Unauthorized || httpResponseMessage.StatusCode == HttpStatusCode.Forbidden)
			{
				return (Ok: false, Message: "账号或应用密码不对（坚果云要求用网页端生成的「应用密码」，不是登录密码）。");
			}
			if (!httpResponseMessage.IsSuccessStatusCode)
			{
				return (Ok: false, Message: "连接失败：HTTP " + (int)httpResponseMessage.StatusCode + " " + httpResponseMessage.ReasonPhrase);
			}
			return (Ok: true, Message: "连接成功。");
		}
		catch (TaskCanceledException)
		{
			return (Ok: false, Message: "连接超时，检查网络或地址。");
		}
		catch (Exception ex2)
		{
			return (Ok: false, Message: "连接失败：" + ex2.Message);
		}
	}

	public async Task<bool> EnsureDirAsync(string relativeDir, CancellationToken ct = default(CancellationToken))
	{
		string text = (relativeDir ?? string.Empty).Trim().Trim('/');
		if (text.Length == 0)
		{
			return true;
		}
		string acc = string.Empty;
		string[] array = text.Split('/', StringSplitOptions.RemoveEmptyEntries);
		string[] array2 = array;
		foreach (string text2 in array2)
		{
			acc = ((acc.Length == 0) ? text2 : (acc + "/" + text2));
			try
			{
				using HttpRequestMessage req = new HttpRequestMessage(new HttpMethod("MKCOL"), BuildUrl(acc, asDirectory: true));
				using HttpResponseMessage httpResponseMessage = await _http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
				if (httpResponseMessage.IsSuccessStatusCode || httpResponseMessage.StatusCode == HttpStatusCode.MethodNotAllowed)
				{
					continue;
				}
				return false;
			}
			catch
			{
				return false;
			}
		}
		return true;
	}

	public async Task<(bool Ok, string Message)> UploadFileAsync(string relativePath, string localFile, CancellationToken ct = default(CancellationToken))
	{
		try
		{
			using StreamContent content = new StreamContent(File.OpenRead(localFile));
			content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
			using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Put, BuildUrl(relativePath))
			{
				Content = content
			};
			req.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
			using HttpResponseMessage httpResponseMessage = await _http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!httpResponseMessage.IsSuccessStatusCode && httpResponseMessage.StatusCode != HttpStatusCode.PreconditionFailed)
			{
				return (Ok: false, Message: "上传失败：HTTP " + (int)httpResponseMessage.StatusCode);
			}
			return (Ok: true, Message: "已上传 " + relativePath);
		}
		catch (Exception ex)
		{
			return (Ok: false, Message: "上传失败：" + ex.Message);
		}
	}

	public async Task<(bool Ok, bool Conflict, string? Error)> PutConditionalTextAsync(string relativePath, string text, bool createOnly, string? expectedTag, CancellationToken ct = default(CancellationToken))
	{
		try
		{
			using StringContent content = new StringContent(text, Encoding.UTF8, "application/json");
			using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Put, BuildUrl(relativePath))
			{
				Content = content
			};
			if (createOnly)
			{
				req.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
			}
			else
			{
				if (!EntityTagHeaderValue.TryParse(expectedTag, out EntityTagHeaderValue? parsedValue) || parsedValue.IsWeak || !(parsedValue.Tag != "*"))
				{
					return (Ok: false, Conflict: false, Error: "云端没有提供可核对的清单版本，未覆盖原清单。");
				}
				req.Headers.IfMatch.Add(parsedValue);
			}
			using HttpResponseMessage httpResponseMessage = await _http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false);
			HttpStatusCode statusCode = httpResponseMessage.StatusCode;
			bool item = ((statusCode == HttpStatusCode.Conflict || statusCode == HttpStatusCode.PreconditionFailed) ? true : false);
			return httpResponseMessage.IsSuccessStatusCode ? (Ok: true, Conflict: false, Error: null) : (Ok: false, Conflict: item, Error: $"保留原清单：HTTP {httpResponseMessage.StatusCode}");
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception ex2)
		{
			return (Ok: false, Conflict: false, Error: "保存云端清单失败：" + ex2.Message);
		}
	}

	public async Task<(bool Ok, string? Error)> DownloadFileAsync(string relativePath, string localFile, CancellationToken ct = default(CancellationToken))
	{
		_ = 2;
		try
		{
			using HttpResponseMessage resp = await _http.GetAsync(BuildUrl(relativePath), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (resp.StatusCode == HttpStatusCode.NotFound)
			{
				return (Ok: false, Error: "云端没有这个文件。");
			}
			if (!resp.IsSuccessStatusCode)
			{
				return (Ok: false, Error: "下载失败：HTTP " + (int)resp.StatusCode);
			}
			FileStream fs = new FileStream(localFile, FileMode.Create, FileAccess.Write, FileShare.None);
			try
			{
				await using Stream src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
				byte[] buf = new byte[81920];
				using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
				while (true)
				{
					idle.CancelAfter(TimeSpan.FromSeconds(45));
					int read;
					try
					{
						read = await src.ReadAsync(buf, idle.Token).ConfigureAwait(continueOnCapturedContext: false);
					}
					catch (OperationCanceledException) when (!ct.IsCancellationRequested)
					{
						throw new TimeoutException("云存档下载长时间无进度");
					}
					finally
					{
						idle.CancelAfter(Timeout.Infinite);
					}
					if (read <= 0) break;
					await fs.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
			finally
			{
				if (fs != null)
				{
					await fs.DisposeAsync();
				}
			}
			return (Ok: true, Error: null);
		}
		catch (Exception ex)
		{
			return (Ok: false, Error: "下载失败：" + ex.Message);
		}
	}

	public async Task<(WebDavDownloadStatus Status, string? Text, string? Error, string? StrongTag)> ReadVersionedTextAsync(string relativePath, CancellationToken ct = default(CancellationToken))
	{
		_ = 3;
		try
		{
			using HttpResponseMessage resp = await _http.GetAsync(BuildUrl(relativePath), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (resp.StatusCode == HttpStatusCode.NotFound)
			{
				return (Status: WebDavDownloadStatus.NotFound, Text: null, Error: null, StrongTag: null);
			}
			HttpStatusCode statusCode = resp.StatusCode;
			if ((statusCode == HttpStatusCode.Unauthorized || statusCode == HttpStatusCode.Forbidden) ? true : false)
			{
				return (Status: WebDavDownloadStatus.Failed, Text: null, Error: $"鉴权失败（HTTP {resp.StatusCode}），检查应用密码或目录权限。", StrongTag: null);
			}
			if (!resp.IsSuccessStatusCode)
			{
				return (Status: WebDavDownloadStatus.Failed, Text: null, Error: $"HTTP {resp.StatusCode} {resp.ReasonPhrase}", StrongTag: null);
			}
			long? contentLength = resp.Content.Headers.ContentLength;
			if (contentLength.HasValue && contentLength.GetValueOrDefault() > 16777216)
			{
				return (Status: WebDavDownloadStatus.Failed, Text: null, Error: "云端清单体积异常。", StrongTag: null);
			}
			Stream input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
			(WebDavDownloadStatus Failed, string?, string?, string?) result;
			try
			{
				using MemoryStream copy = new MemoryStream();
				byte[] buffer = new byte[81920];
				using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
				while (true)
				{
					idle.CancelAfter(TimeSpan.FromSeconds(45));
					int num;
					try
					{
						num = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(continueOnCapturedContext: false);
					}
					catch (OperationCanceledException) when (!ct.IsCancellationRequested)
					{
						result = (Failed: WebDavDownloadStatus.Failed, null, "云端读取长时间无进度", null);
						break;
					}
					finally
					{
						idle.CancelAfter(Timeout.Infinite);
					}
					if (num != 0)
					{
						if (copy.Length + num > 16777216)
						{
							result = (Failed: WebDavDownloadStatus.Failed, null, "云端清单体积异常。", null);
							break;
						}
						copy.Write(buffer, 0, num);
						continue;
					}
					string item = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(copy.ToArray()).TrimStart('\ufeff');
					EntityTagHeaderValue? eTag = resp.Headers.ETag;
					string? item2 = ((eTag != null && !eTag.IsWeak) ? eTag.ToString() : null);
					result = (Failed: WebDavDownloadStatus.Found, item, null, item2);
					break;
				}
			}
			finally
			{
				if (input != null)
				{
					await input.DisposeAsync();
				}
			}
			return result;
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			throw;
		}
		catch (TaskCanceledException)
		{
			return (Status: WebDavDownloadStatus.Failed, Text: null, Error: "请求超时", StrongTag: null);
		}
		catch (Exception ex3)
		{
			return (Status: WebDavDownloadStatus.Failed, Text: null, Error: ex3.Message, StrongTag: null);
		}
	}

	public async Task<bool> DeleteAsync(string relativePath, CancellationToken ct = default(CancellationToken))
	{
		try
		{
			using HttpResponseMessage httpResponseMessage = await _http.DeleteAsync(BuildUrl(relativePath), ct).ConfigureAwait(continueOnCapturedContext: false);
			return httpResponseMessage.IsSuccessStatusCode || httpResponseMessage.StatusCode == HttpStatusCode.NotFound;
		}
		catch
		{
			return false;
		}
	}

	public async Task<HashSet<string>> ListObjectsAsync(string dir, CancellationToken ct)
	{
		using HttpRequestMessage req = new HttpRequestMessage(new HttpMethod("PROPFIND"), BuildUrl(dir, asDirectory: true));
		req.Headers.Add("Depth", "1");
		req.Content = new StringContent("<D:propfind xmlns:D='DAV:'><D:prop><D:getcontentlength/></D:prop></D:propfind>", Encoding.UTF8, "application/xml");
		using HttpResponseMessage resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
		HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
		if (resp.StatusCode == HttpStatusCode.NotFound)
		{
			return names;
		}
		resp.EnsureSuccessStatusCode();
		Stream input = await resp.Content.ReadAsStreamAsync(ct);
		HashSet<string> result;
		try
		{
			using XmlReader reader = XmlReader.Create(input, new XmlReaderSettings
			{
				Async = true,
				DtdProcessing = DtdProcessing.Prohibit,
				XmlResolver = null,
				MaxCharactersInDocument = 16777216L
			});
			XDocument obj = await XDocument.LoadAsync(reader, LoadOptions.None, ct);
			XNamespace xNamespace = "DAV:";
			if (obj.Root?.Name != xNamespace + "multistatus")
			{
				throw new InvalidDataException();
			}
			foreach (XElement item in obj.Root.Elements(xNamespace + "response"))
			{
				string? obj2 = item.Element(xNamespace + "href")?.Value;
				if (string.IsNullOrEmpty(obj2))
				{
					throw new InvalidDataException();
				}
				string text = Uri.UnescapeDataString(obj2.Split('/').Last());
				if (Regex.IsMatch(text, "^[a-f0-9]{64}[.](zip|json)$"))
				{
					names.Add(text);
				}
			}
			result = names;
		}
		finally
		{
			if (input != null)
			{
				await input.DisposeAsync();
			}
		}
		return result;
	}

	public async Task<(HashSet<string> SubDirs, HashSet<string> Files)> ListDirectoryEntriesAsync(string dir, CancellationToken ct)
	{
		HashSet<string> subDirs = new HashSet<string>(StringComparer.Ordinal);
		HashSet<string> files = new HashSet<string>(StringComparer.Ordinal);
		using HttpRequestMessage req = new HttpRequestMessage(new HttpMethod("PROPFIND"), BuildUrl(dir, asDirectory: true));
		req.Headers.Add("Depth", "1");
		req.Content = new StringContent("<D:propfind xmlns:D='DAV:'><D:prop><D:resourcetype/><D:getcontentlength/></D:prop></D:propfind>", Encoding.UTF8, "application/xml");
		using HttpResponseMessage resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (resp.StatusCode == HttpStatusCode.NotFound)
		{
			return (SubDirs: subDirs, Files: files);
		}
		resp.EnsureSuccessStatusCode();
		Stream input = await resp.Content.ReadAsStreamAsync(ct);
		(HashSet<string> SubDirs, HashSet<string> Files) result3;
		try
		{
			using XmlReader reader = XmlReader.Create(input, new XmlReaderSettings
			{
				Async = true,
				DtdProcessing = DtdProcessing.Prohibit,
				XmlResolver = null,
				MaxCharactersInDocument = 16777216L
			});
			XDocument obj = await XDocument.LoadAsync(reader, LoadOptions.None, ct);
			XNamespace xNamespace = "DAV:";
			if (obj.Root?.Name != xNamespace + "multistatus")
			{
				throw new InvalidDataException();
			}
			string text = BuildUrl(dir, asDirectory: true);
			Uri? result4;
			string text2 = (Uri.TryCreate(text, UriKind.Absolute, out result4) ? result4.AbsolutePath.Trim('/') : text.Trim('/'));
			foreach (XElement item in obj.Root.Elements(xNamespace + "response"))
			{
				string? text3 = item.Element(xNamespace + "href")?.Value;
				if (string.IsNullOrEmpty(text3))
				{
					continue;
				}
				Uri? result5;
				string text4 = Uri.UnescapeDataString(Uri.TryCreate(text3, UriKind.Absolute, out result5) ? result5.AbsolutePath : text3).Replace('\\', '/').Trim('/');
				string text5;
				if (text2.Length == 0)
				{
					text5 = text4;
				}
				else
				{
					if (text4.Equals(text2, StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					if (text4.StartsWith(text2 + "/", StringComparison.OrdinalIgnoreCase))
					{
						string text6 = text4;
						int num = text2.Length + 1;
						text5 = text6.Substring(num, text6.Length - num);
					}
					else
					{
						string text7 = Uri.UnescapeDataString(text2);
						if (text4.Equals(text7, StringComparison.OrdinalIgnoreCase) || !text4.StartsWith(text7 + "/", StringComparison.OrdinalIgnoreCase))
						{
							continue;
						}
						string text8 = text4;
						int num2 = text7.Length + 1;
						text5 = text8.Substring(num2, text8.Length - num2);
					}
				}
				if (string.IsNullOrWhiteSpace(text5))
				{
					continue;
				}
				int num3 = text5.IndexOf('/');
				if (num3 >= 0)
				{
					string text9 = text5.Substring(0, num3);
					bool flag = !string.IsNullOrWhiteSpace(text9);
					if (flag)
					{
						flag = (!(text9 == ".") && !(text9 == "..")) || 1 == 0;
					}
					if (flag)
					{
						subDirs.Add(text9);
					}
				}
				else if (!(text5 == ".") && !(text5 == ".."))
				{
					if (text3.EndsWith("/", StringComparison.Ordinal) || item.Descendants(xNamespace + "collection").Any())
					{
						subDirs.Add(text5);
					}
					else if (text5.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || text5.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
					{
						files.Add(text5);
					}
				}
			}
			result3 = (SubDirs: subDirs, Files: files);
		}
		finally
		{
			if (input != null)
			{
				await input.DisposeAsync();
			}
		}
		return result3;
	}

	public async Task<bool> VerifyZipAsync(string path, string expected, long length, CancellationToken ct)
	{
		using HttpResponseMessage resp = await _http.GetAsync(BuildUrl(path), HttpCompletionOption.ResponseHeadersRead, ct);
		if (resp.StatusCode == HttpStatusCode.NotFound)
		{
			return false;
		}
		resp.EnsureSuccessStatusCode();
		long? contentLength = resp.Content.Headers.ContentLength;
		if (contentLength.HasValue && contentLength.GetValueOrDefault() != length)
		{
			throw new InvalidDataException();
		}
		Stream stream = await resp.Content.ReadAsStreamAsync(ct);
		bool result;
		try
		{
			using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			byte[] buffer = new byte[81920];
			int num;
			while ((num = await stream.ReadAsync(buffer, ct)) > 0)
			{
				long num2;
				length = (num2 = length - num);
				if (num2 < 0)
				{
					throw new InvalidDataException();
				}
				hash.AppendData(buffer, 0, num);
			}
			if (length != 0L || !Convert.ToHexString(hash.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidDataException();
			}
			result = true;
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

	public void Dispose()
	{
		_http.Dispose();
	}
}
