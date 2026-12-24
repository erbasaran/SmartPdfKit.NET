namespace SmartPdfKit.Models
{
	/// <summary>
	/// Encryption algorithms for protecting a PDF.
	/// </summary>
	public enum PdfEncryption
	{
		/// <summary>
		/// AES with a 128-bit key (PDF 1.6). Supported by practically every PDF reader.
		/// </summary>
		Aes128,

		/// <summary>
		/// AES with a 256-bit key (PDF 2.0). Much more resistant to password guessing, but not supported by readers older than Acrobat X.
		/// </summary>
		Aes256
	}
}
