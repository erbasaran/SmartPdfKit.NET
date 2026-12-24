using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SmartPdfKit.Infrastructure.Helpers
{
	/// <summary>
	/// Internal stream helpers for handling streams within the infrastructure.
	/// </summary>
	internal static class StreamHelpers
	{
		private const int BufferSize = 81920;

		/// <summary>
		/// Ensures the input stream is seekable and set to the beginning.
		/// If not seekable, copies it into a MemoryStream.
		/// </summary>
		public static Stream EnsureSeekable(Stream stream)
		{
			if (stream.CanSeek)
			{
				stream.Position = 0;
				return stream;
			}
			var ms = new MemoryStream();
			stream.CopyTo(ms);
			ms.Position = 0;
			return ms;
		}

		/// <summary>
		/// Runs an action against a seekable view of <paramref name="stream"/> that starts at the beginning,
		/// disposing the temporary copy if one had to be made. The caller's stream is never disposed.
		/// </summary>
		public static T UseSeekable<T>(Stream stream, Func<Stream, T> action)
		{
			var seekable = EnsureSeekable(stream);
			try
			{
				return action(seekable);
			}
			finally
			{
				if (!ReferenceEquals(seekable, stream))
				{
					seekable.Dispose();
				}
			}
		}

		/// <summary>
		/// Returns the full content of a stream, from its beginning, as a byte array.
		/// The array may be the stream's own buffer and must be treated as read-only.
		/// </summary>
		public static byte[] StreamToBytes(Stream stream)
		{
			byte[] buffer = StreamToBytes(stream, out int length);
			if (buffer.Length != length)
			{
				Array.Resize(ref buffer, length);
			}
			return buffer;
		}

		/// <summary>
		/// Returns the full content of a stream, from its beginning, in a buffer that may be longer than the content.
		/// The buffer may be the stream's own and must be treated as read-only.
		/// </summary>
		public static byte[] StreamToBytes(Stream stream, out int length)
		{
			if (stream is MemoryStream memory)
			{
				if (memory.TryGetBuffer(out var segment) && segment.Array != null && segment.Offset == 0)
				{
					length = segment.Count;
					return segment.Array;
				}
				var content = memory.ToArray();
				length = content.Length;
				return content;
			}

			if (stream.CanSeek)
			{
				stream.Position = 0;
			}
			using (var copy = new MemoryStream())
			{
				stream.CopyTo(copy);
				length = (int)copy.Length;
				return copy.GetBuffer();
			}
		}

		/// <summary>
		/// Writes the rest of a stream to a file, replacing any existing file.
		/// </summary>
		public static async Task WriteToFileAsync(Stream content, string path, CancellationToken cancellationToken)
		{
			using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
			{
				await content.CopyToAsync(file, BufferSize, cancellationToken).ConfigureAwait(false);
			}
		}
	}
}
