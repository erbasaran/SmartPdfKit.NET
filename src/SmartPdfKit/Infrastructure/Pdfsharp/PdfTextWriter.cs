using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SmartPdfKit.Exceptions;
using SmartPdfKit.Models;

namespace SmartPdfKit.Infrastructure.Pdfsharp
{
	/// <summary>
	/// Writes plain text to PDF pages with word wrapping and automatic page breaks.
	/// </summary>
	internal sealed class PdfTextWriter : IDisposable
	{
		private const string Tab = "    ";
		private const double Tolerance = 0.01;

		private readonly PdfDocument _document;
		private readonly XFont _font;
		private readonly double _fontSize;
		private readonly double _margin;
		private readonly double _lineSpacing;
		private readonly double _printableWidth;
		private readonly double _spaceWidth;
		private readonly double _bottom;
		private readonly Dictionary<string, double> _widths = new Dictionary<string, double>();
		private XGraphics _graphics;
		private double _y;

		public PdfTextWriter(PdfDocument document, TextToPdfOptions options)
		{
			_document = document;
			_font = new XFont(options.FontName, options.FontSize, XFontStyleEx.Regular);
			_fontSize = options.FontSize;
			_margin = options.Margin;
			_lineSpacing = options.FontSize * 1.2;

			var page = document.AddPage();
			_graphics = XGraphics.FromPdfPage(page);
			_y = _margin;
			_printableWidth = page.Width.Point - 2 * _margin;
			_bottom = page.Height.Point - _margin;
			if (_printableWidth <= 0 || _margin + _fontSize > _bottom)
			{
				_graphics.Dispose();
				throw new PdfProcessingException("The page margin leaves no room for text.");
			}
			_spaceWidth = Measure(" ");
		}

		/// <summary>
		/// Writes the text. Line feeds start a new line and form feeds start a new page.
		/// </summary>
		public void Write(string text, CancellationToken cancellationToken)
		{
			foreach (var line in text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None))
			{
				var sections = line.Split('\f');
				for (int i = 0; i < sections.Length; i++)
				{
					if (i > 0)
					{
						StartPage();
					}
					// The empty text around a form feed is not a line of its own.
					if (sections[i].Length > 0 || sections.Length == 1)
					{
						WriteLine(sections[i].Replace("\t", Tab), cancellationToken);
					}
				}
			}
		}

		public void Dispose() => _graphics.Dispose();

		private void WriteLine(string line, CancellationToken cancellationToken)
		{
			foreach (var wrapped in Wrap(line))
			{
				cancellationToken.ThrowIfCancellationRequested();
				if (_y + _fontSize > _bottom)
				{
					StartPage();
				}
				if (wrapped.Length > 0)
				{
					_graphics.DrawString(wrapped, _font, XBrushes.Black, _margin, _y + _fontSize);
				}
				_y += _lineSpacing;
			}
		}

		private void StartPage()
		{
			_graphics.Dispose();
			_graphics = XGraphics.FromPdfPage(_document.AddPage());
			_y = _margin;
		}

		private double Measure(string text)
		{
			if (!_widths.TryGetValue(text, out double width))
			{
				width = _graphics.MeasureString(text, _font).Width;
				_widths.Add(text, width);
			}
			return width;
		}

		/// <summary>
		/// Wraps a line at spaces. Glyph advances are additive, so it is enough to measure each distinct word once.
		/// </summary>
		private IEnumerable<string> Wrap(string line)
		{
			var current = new StringBuilder();
			double currentWidth = 0;
			bool isEmpty = true;

			foreach (var word in line.Split(' '))
			{
				double wordWidth = word.Length == 0 ? 0 : Measure(word);
				if (!isEmpty && currentWidth + _spaceWidth + wordWidth > _printableWidth + Tolerance)
				{
					yield return current.ToString();
					current.Clear();
					currentWidth = 0;
					isEmpty = true;
				}

				if (!isEmpty)
				{
					current.Append(' ');
					currentWidth += _spaceWidth;
				}

				if (wordWidth <= _printableWidth + Tolerance)
				{
					current.Append(word);
					currentWidth += wordWidth;
				}
				else
				{
					// The word does not fit on any line, so break it between characters.
					for (int i = 0; i < word.Length;)
					{
						int length = char.IsSurrogatePair(word, i) ? 2 : 1;
						string character = word.Substring(i, length);
						double width = Measure(character);
						if (current.Length > 0 && currentWidth + width > _printableWidth + Tolerance)
						{
							yield return current.ToString();
							current.Clear();
							currentWidth = 0;
						}
						current.Append(character);
						currentWidth += width;
						i += length;
					}
				}
				isEmpty = false;
			}

			yield return current.ToString();
		}
	}
}
