using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace SmartPdfKit.Infrastructure.Pdfsharp
{
	/// <summary>
	/// Indexes the TrueType fonts installed on the machine by family name and style.
	/// Only the font headers are read, once per process, on first use.
	/// </summary>
	internal sealed class SystemFontIndex
	{
		private static readonly Lazy<SystemFontIndex> _shared = new Lazy<SystemFontIndex>(() => new SystemFontIndex(GetFontDirectories()));

		private static readonly string[] _sansSerif = { "Arial", "Liberation Sans", "Helvetica", "DejaVu Sans", "Noto Sans" };
		private static readonly string[] _serif = { "Times New Roman", "Liberation Serif", "Times", "DejaVu Serif", "Noto Serif" };
		private static readonly string[] _monospace = { "Courier New", "Liberation Mono", "Courier", "DejaVu Sans Mono", "Noto Sans Mono" };

		private readonly Dictionary<string, List<FontFace>> _families = new Dictionary<string, List<FontFace>>(StringComparer.OrdinalIgnoreCase);

		internal SystemFontIndex(IEnumerable<string> directories)
		{
			foreach (var file in directories.SelectMany(EnumerateFontFiles))
			{
				var face = TryReadFace(file);
				if (face == null)
				{
					continue;
				}
				if (!_families.TryGetValue(face.Family, out var faces))
				{
					_families[face.Family] = faces = new List<FontFace>();
				}
				faces.Add(face);
			}
		}

		/// <summary>
		/// Gets the index of the fonts installed on this machine.
		/// </summary>
		public static SystemFontIndex Shared => _shared.Value;

		/// <summary>
		/// Finds the best installed face: the requested family, then a metric-compatible or similar family,
		/// then any installed font. Returns null only if the machine has no usable TrueType font.
		/// </summary>
		public FontFace? Find(string familyName, bool bold, bool italic)
		{
			foreach (var family in GetCandidates(familyName))
			{
				if (_families.TryGetValue(family, out var faces))
				{
					return SelectFace(faces, bold, italic);
				}
			}

			// Ordered so that the same machine always picks the same font.
			var any = _families.Keys.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
			return any == null ? null : SelectFace(_families[any], bold, italic);
		}

		private static IEnumerable<string> GetCandidates(string familyName)
		{
			yield return familyName;

			string[] similar;
			switch (familyName.ToLowerInvariant())
			{
				case "times":
				case "times new roman":
				case "times-roman":
				case "serif":
					similar = _serif;
					break;
				case "courier":
				case "courier new":
				case "monospace":
					similar = _monospace;
					break;
				default:
					similar = _sansSerif;
					break;
			}

			foreach (var family in similar)
			{
				yield return family;
			}
		}

		private static FontFace SelectFace(List<FontFace> faces, bool bold, bool italic)
		{
			// A wrong slant is less noticeable than a wrong weight.
			return faces
				.OrderBy(face => (face.IsBold == bold ? 0 : 2) + (face.IsItalic == italic ? 0 : 1))
				.ThenBy(face => face.FilePath, StringComparer.OrdinalIgnoreCase)
				.First();
		}

		private static IEnumerable<string> GetFontDirectories()
		{
			string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

			if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
			{
				yield return Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
				yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
			}
			else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
			{
				yield return "/System/Library/Fonts";
				yield return "/Library/Fonts";
				yield return Path.Combine(home, "Library", "Fonts");
			}
			else
			{
				yield return "/usr/share/fonts";
				yield return "/usr/local/share/fonts";
				yield return Path.Combine(home, ".local", "share", "fonts");
				yield return Path.Combine(home, ".fonts");
			}
		}

		private static IEnumerable<string> EnumerateFontFiles(string root)
		{
			// Walks manually because one unreadable directory must not hide all other fonts.
			var pending = new Stack<string>();
			pending.Push(root);
			while (pending.Count > 0)
			{
				string directory = pending.Pop();
				string[] files;
				string[] children;
				try
				{
					files = Directory.GetFiles(directory);
					children = Directory.GetDirectories(directory);
				}
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
				{
					continue;
				}

				foreach (var child in children)
				{
					pending.Push(child);
				}
				foreach (var file in files)
				{
					if (file.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase))
					{
						yield return file;
					}
				}
			}
		}

		private static FontFace? TryReadFace(string path)
		{
			try
			{
				using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
				{
					var header = ReadBlock(stream, 0, 12);
					uint version = ReadUInt32(header, 0);
					if (version != 0x00010000 && version != 0x74727565) // "true"
					{
						return null; // PDFsharp only embeds fonts with TrueType outlines.
					}

					int tableCount = ReadUInt16(header, 4);
					var directory = ReadBlock(stream, 12, tableCount * 16);
					byte[]? names = null;
					bool bold = false;
					bool italic = false;
					for (int i = 0; i < tableCount; i++)
					{
						int entry = i * 16;
						string tag = Encoding.ASCII.GetString(directory, entry, 4);
						long offset = ReadUInt32(directory, entry + 8);
						if (tag == "name")
						{
							names = ReadBlock(stream, offset, checked((int)Math.Min(ReadUInt32(directory, entry + 12), 1024 * 1024)));
						}
						else if (tag == "head")
						{
							int macStyle = ReadUInt16(ReadBlock(stream, offset + 44, 2), 0);
							bold = (macStyle & 1) != 0;
							italic = (macStyle & 2) != 0;
						}
					}

					string? family = names == null ? null : ReadFamilyName(names);
					return string.IsNullOrWhiteSpace(family) ? null : new FontFace(path, family!, bold, italic);
				}
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is OverflowException)
			{
				return null; // Damaged or unreadable font file.
			}
		}

		private static string? ReadFamilyName(byte[] table)
		{
			const int FamilyNameId = 1;
			const int EnglishUnitedStates = 0x0409;

			int count = ReadUInt16(table, 2);
			int storage = ReadUInt16(table, 4);
			string? fallback = null;
			for (int i = 0; i < count; i++)
			{
				int record = 6 + i * 12;
				if (ReadUInt16(table, record + 6) != FamilyNameId)
				{
					continue;
				}

				int platform = ReadUInt16(table, record);
				int length = ReadUInt16(table, record + 8);
				int offset = storage + ReadUInt16(table, record + 10);
				if (platform == 3 || platform == 0)
				{
					string name = Encoding.BigEndianUnicode.GetString(table, offset, length);
					if (ReadUInt16(table, record + 4) == EnglishUnitedStates)
					{
						return name;
					}
					fallback = name;
				}
				else if (fallback == null && platform == 1)
				{
					fallback = Encoding.ASCII.GetString(table, offset, length);
				}
			}
			return fallback;
		}

		private static byte[] ReadBlock(Stream stream, long offset, int length)
		{
			var buffer = new byte[length];
			stream.Position = offset;
			int read = 0;
			while (read < length)
			{
				int chunk = stream.Read(buffer, read, length - read);
				if (chunk == 0)
				{
					throw new EndOfStreamException();
				}
				read += chunk;
			}
			return buffer;
		}

		private static int ReadUInt16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

		private static uint ReadUInt32(byte[] data, int offset) => ((uint)ReadUInt16(data, offset) << 16) | (uint)ReadUInt16(data, offset + 2);

		/// <summary>
		/// A single installed font file.
		/// </summary>
		internal sealed class FontFace
		{
			public FontFace(string filePath, string family, bool isBold, bool isItalic)
			{
				FilePath = filePath;
				Family = family;
				IsBold = isBold;
				IsItalic = isItalic;
			}

			public string FilePath { get; }

			public string Family { get; }

			public bool IsBold { get; }

			public bool IsItalic { get; }
		}
	}
}
