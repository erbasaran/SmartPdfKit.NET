using System;

namespace SmartPdfKit.Infrastructure.Rendering
{
	/// <summary>
	/// Former name of <see cref="PdfiumRenderer"/>, kept so that existing code continues to compile.
	/// Docnet.Core is no longer used because it ships an outdated PDFium without security fixes.
	/// </summary>
	[Obsolete("Use PdfiumRenderer instead. Docnet.Core is no longer used.")]
	public class DocnetRenderer : PdfiumRenderer
	{
	}
}
