using System;
using System.Collections.Concurrent;
using System.IO;
using PdfSharp.Fonts;

namespace SmartPdfKit.Infrastructure.Pdfsharp
{
	/// <summary>
	/// Font resolver for PDFsharp Core that uses the TrueType fonts installed on Windows, Linux and macOS.
	/// If the requested family is not installed, a similar one is used instead (for example Liberation Sans for Arial).
	/// </summary>
	public class FallbackFontResolver : IFontResolver
	{
		private static readonly ConcurrentDictionary<string, byte[]> _fontCache = new(StringComparer.Ordinal);

		/// <inheritdoc/>
		public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
		{
			var face = SystemFontIndex.Shared.Find(familyName, bold, italic);
			return face == null
				? null
				: new FontResolverInfo(face.FilePath, bold && !face.IsBold, italic && !face.IsItalic);
		}

		/// <inheritdoc/>
		public byte[]? GetFont(string faceName)
		{
			if (_fontCache.TryGetValue(faceName, out var cached))
			{
				return cached;
			}

			// ResolveTypeface uses the file path as the face name; anything else is treated as a family name.
			string? path = File.Exists(faceName) ? faceName : SystemFontIndex.Shared.Find(faceName, false, false)?.FilePath;
			return path == null ? null : _fontCache.GetOrAdd(faceName, _ => File.ReadAllBytes(path));
		}
	}
}
