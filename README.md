# SmartPdfKit

[![NuGet Version](https://img.shields.io/nuget/v/SmartPdfKit.svg)](https://www.nuget.org/packages/SmartPdfKit)
[![License](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

**SmartPdfKit** is an enterprise-grade, production-ready, cross-platform PDF toolkit for .NET. Inspired by the extensive capabilities of Stirling-PDF, it is designed from the ground up for high-performance stream processing, thread safety, clean architecture, and low memory footprints.

It targets **.NET 11**, **.NET 10** and **.NET Standard 2.0**, and runs on **Windows, Linux and macOS** without platform-specific code.

---

## What's New in 1.1.0

**Added**
- .NET 11 target.
- AES-256 encryption (`ProtectionOptions.Encryption`).
- `SetMetadata` and `Unprotect` steps in `SmartPdfEditor`.
- File operations can write to the file they read from.

**Changed: please check these when you upgrade**
- **Rendering** uses `PdfiumRenderer`, based on a current PDFium build. `DocnetRenderer` still works but is obsolete, and the `Docnet.Core` dependency is gone.
- **Rendered images** have a white background and include annotations and form field values. JPEG pages used to be black and PNG pages transparent.
- **Text extraction** puts line breaks between lines and spaces between words, instead of running them together.
- **Crop margins** refer to the page as it is displayed, after rotation and any earlier crop.
- **Page ranges** in `SplitOptions.Ranges` must be valid and start inside the document. Invalid ranges throw `PdfProcessingException` instead of being skipped.
- **Invalid options**, such as an `ImageQuality` above 100 or `ProtectAsync` without a password, throw `ArgumentException`.
- **Fonts**: `FontName` is now respected. Before, all text was drawn in Arial or a similar font.
- **Compression** returns the original document when the result would not be smaller, and leaves CMYK images unchanged.
- **`SmartPdfEditor.SaveAsync()`** returns a stream that you own. Dispose it yourself; disposing the editor no longer closes it.
- **`PermitModify = false`** also forbids inserting, deleting and rotating pages.

**Fixed**
- `AddSmartPdfKit()` works without registered logging and keeps your own service registrations.
- `RemovePagesAsync` no longer removes extra pages when a page number is repeated.
- Text around a form feed (`\f`) is no longer lost, and long words wrap inside the margins.
- Watermarks are centered and upright on rotated or cropped pages, and an `Opacity` of 0 is invisible instead of fully opaque.
- Compression keeps gray images gray and no longer merges different images that contain the same bytes.
- Searchable OCR pages have the same size as the original pages.
- Split and image file patterns without `{0}` no longer overwrite their own output.

---

## Features

- 📑 **PDF Merge**: Combine multiple PDF files/streams into a single document.
- ✂️ **PDF Split**: Split PDFs into individual pages, fixed-size chunks, or custom page ranges.
- 🗜️ **PDF Compress**: Optimize content streams and strip metadata to minimize file sizes.
- 📐 **PDF Crop**: Crop page boundaries using absolute points or percentage-based margins.
- 🔄 **PDF Rotate**: Rotate pages in multiples of 90 degrees.
- 🔍 **PDF OCR**: Extract layout-accurate text and convert scanned PDFs into searchable PDFs (using Tesseract).
- 🖼️ **PDF ↔ Image Conversion**: Render PDF pages to PNG/JPEG images, and compile images back to PDF.
- 📝 **PDF ↔ Text Conversion**: Extract layout-accurate text from PDFs, and convert plain text (with Form-Feed `\f` page breaks) into formatted PDFs.
- ❌ **Remove Pages**: Delete specific pages from a document safely.
- ✍️ **Metadata Editing**: Read and write document information fields (Title, Author, Subject, Keywords, Creator, Creation/Modification dates).
- 🔒 **PDF Encryption & Decryption**: Secure PDF documents with AES-128 or AES-256 using User/Owner passwords and restrict permissions (printing, modifying, content copying).
- 🎨 **Text Watermarking**: Apply semi-transparent rotated text watermarks on top of PDF pages.
- 📂 **Page Extraction**: Extract specific page indices into a new PDF document.
- 🔗 **Fluent API**: Chain operations on PDF streams/files in a single readable pipeline.

---

## Supported Platforms & Prerequisites

SmartPdfKit is designed to be cross-platform, running on **Windows, Linux, and macOS**. Because it relies on some native engines (like PDFium for image rendering and Tesseract for OCR), please review the requirements below.

### 💻 Windows
Works **out-of-the-box** without any additional dependencies. All native binaries (PDFium, SkiaSharp and Tesseract) come with the NuGet packages.

### 🐧 Linux & Docker
Rendering, compression and all other PDF operations need no native system packages. `libgdiplus` is not used.

- **Fonts**: Writing text (text to PDF, watermarks) needs at least one TrueType font. Slim containers have none, so install a font package. `fonts-liberation` provides metric-compatible replacements for Arial, Times New Roman and Courier New.
- **OCR**: The `TesseractOCR` package ships the Tesseract and Leptonica libraries, but not the image and compression libraries they depend on. On Alpine, `apk add tesseract-ocr` installs them. On Debian, Ubuntu and other glibc distributions, the distribution's own packages may not match; see [Linux native libraries](https://github.com/Sicos1977/TesseractOCR#linux-native-libraries) for a setup that does. If you do not use OCR, you can ignore this.

```dockerfile
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
WORKDIR /app
EXPOSE 8080

# Fonts for text to PDF conversion and watermarks
RUN apt-get update && apt-get install -y --no-install-recommends fonts-liberation \
    && rm -rf /var/lib/apt/lists/*

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
# (Standard Build Steps...)
```

### 🍎 macOS
Works without additional dependencies, except for OCR. See [macOS native libraries](https://github.com/Sicos1977/TesseractOCR#macos-native-libraries).

---

## Dependency Information

To prevent restrictive **AGPL licensing constraints** (associated with libraries like iText), SmartPdfKit uses only highly permissive **MIT** and **Apache 2.0** licensed dependencies:

1. **PDFsharp (6.2.4)** [MIT]: Core PDF syntax and page structural operations. *(Pinned to the final MIT-licensed release; 6.5.0+ switched to AGPL-3.0 / commercial dual-licensing).*
2. **PdfPig (0.1.16)** [Apache 2.0]: Text extraction.
3. **PDFtoImage (6.1.0)** [MIT]: PDFium rendering wrapper, with current PDFium binaries from `bblanchon.PDFium` (162.0.8230).
4. **SkiaSharp (4.159.0)** [MIT]: High-performance cross-platform 2D graphics and image processing. *(Ensures 100% free and open-source compliance without any commercial licensing risks).*
5. **TesseractOCR (5.5.11)** [Apache 2.0]: Actively maintained .NET wrapper for the Tesseract 5.5 OCR engine.

---

## Installation

Install the library via NuGet:

```bash
dotnet add package SmartPdfKit
```

---

## Quick Start

### Method A: Register with Dependency Injection (Recommended)

In your `Program.cs` or startup configuration:

```csharp
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();

// Registers IPdfService, IPdfProcessor, IPdfRenderer, IPdfTextExtractor, IOcrProvider
services.AddSmartPdfKit(); 

var serviceProvider = services.BuildServiceProvider();
var pdfService = serviceProvider.GetRequiredService<IPdfService>();
```

### Method B: Manual Instantiation (Without Dependency Injection)

If you are not using a Dependency Injection container, you can instantiate the service directly:

```csharp
using SmartPdfKit.Services;
using SmartPdfKit.Infrastructure.Pdfsharp;
using SmartPdfKit.Infrastructure.Rendering;
using SmartPdfKit.Infrastructure.Text;
using SmartPdfKit.Infrastructure.Ocr;
using Microsoft.Extensions.Logging.Abstractions;

// 1. Instantiate the infrastructure processors
var processor = new PdfsharpProcessor();
var renderer = new PdfiumRenderer();
var textExtractor = new PdfPigTextExtractor();
var ocrProvider = new TesseractOcrProvider(renderer);

// 2. Instantiate the orchestrator PdfService
var pdfService = new PdfService(
    processor, 
    renderer, 
    textExtractor, 
    NullLogger<PdfService>.Instance, 
    ocrProvider
);
```

---

## Full Usage Examples

Every operation is async-first and exposes two developer-friendly interfaces:
1. **High-Performance Streams**: Best for APIs, web apps, and memory-sensitive workloads.
2. **File Paths (String Overloads)**: Simple file-to-file utility extensions. The output may be the same file as the input.

> [!NOTE]
> **Password-protected documents**: Operations that change a document need the **owner** password in their options, and their result is **no longer encrypted**. Call `ProtectAsync` on the result to protect it again. Rendering, text extraction and reading metadata also accept the user password.

### 📑 PDF Merge
Combine multiple PDFs into a single document.

```csharp
// Option 1: Stream-Based (Recommended for Web/Cloud)
using var s1 = File.OpenRead("file1.pdf");
using var s2 = File.OpenRead("file2.pdf");
using var mergedStream = await pdfService.MergeAsync(new[] { s1, s2 });
using var output = File.Create("merged.pdf");
await mergedStream.CopyToAsync(output);

// Option 2: File-Path Based
var files = new[] { "file1.pdf", "file2.pdf" };
await pdfService.MergeAsync(files, "merged.pdf");
```

### ✂️ PDF Split
Split a PDF into individual 1-page files, fixed intervals, or custom page ranges.

```csharp
// Option 1: Stream-Based
using var sourceStream = File.OpenRead("large.pdf");
var splitStreams = await pdfService.SplitAsync(sourceStream, new SplitOptions
{
    Mode = SplitMode.SplitByRanges,
    Ranges = "1-2, 4-5",          // Split into two PDFs: pages 1-2, and pages 4-5
    PageInterval = 1,             // Ignored when mode is SplitByRanges
    Password = "optionalPassword" // Password if the source PDF is encrypted
});
// (Dispose splitStreams when done)

// Option 2: File-Path Based
await pdfService.SplitAsync("large.pdf", "output_directory", "page_{0}.pdf", new SplitOptions
{
    Mode = SplitMode.SplitFixedSize, // Split in fixed page intervals
    PageInterval = 2,                // Split into 2-page documents
    Ranges = null,                   // Ignored when mode is SplitFixedSize
    Password = null
});
```

### 🗜️ PDF Compress
Optimize content streams and strip metadata to minimize file sizes.

```csharp
var options = new CompressOptions 
{ 
    CompressContentStreams = true, 
    ImageQuality = 60,             // 0-100 quality for re-compressing PDF images
    MaxImageDimension = 1200,      // Resizes images larger than this width/height
    RemoveMetadata = true,         // Strips document information, XMP metadata and page thumbnails
    Password = "optionalPassword"  // Password if the source PDF is encrypted
};

// Option 1: Stream-Based
using var source = File.OpenRead("large.pdf");
using var compressedStream = await pdfService.CompressAsync(source, options);

// Option 2: File-Path Based
await pdfService.CompressAsync("large.pdf", "compressed.pdf", options);
```

### 📐 PDF Crop
Crop page boundaries using absolute points or percentage-based margins.

```csharp
var cropOptions = new CropOptions 
{ 
    Left = 10, 
    Top = 10, 
    Right = 10, 
    Bottom = 10, 
    UsePercentage = true,          // If true, coordinates are percentages (0-100); if false, absolute points.
    Password = "optionalPassword"  // Password if the source PDF is encrypted
};

// Option 1: Stream-Based
using var source = File.OpenRead("input.pdf");
using var croppedStream = await pdfService.CropAsync(source, cropOptions);

// Option 2: File-Path Based
await pdfService.CropAsync("input.pdf", "cropped.pdf", cropOptions);
```

### 🔄 PDF Rotate
Rotate pages in multiples of 90 degrees.

```csharp
// Option 1: Stream-Based
using var source = File.OpenRead("input.pdf");
using var rotatedStream = await pdfService.RotateAsync(source, 90);

// Option 2: File-Path Based
await pdfService.RotateAsync("input.pdf", "rotated.pdf", 90);
```

### ❌ Remove Pages
Delete specific page indices from a PDF.

```csharp
var pagesToRemove = new[] { 2, 4 }; // Deletes the 2nd and 4th pages

// Option 1: Stream-Based
using var source = File.OpenRead("input.pdf");
using var outputStream = await pdfService.RemovePagesAsync(source, pagesToRemove);

// Option 2: File-Path Based
await pdfService.RemovePagesAsync("input.pdf", "output.pdf", pagesToRemove);
```

### 🖼️ PDF to Image Conversion
Render PDF pages into PNG or JPEG images.

```csharp
var options = new ImageConversionOptions 
{ 
    Format = ImageFormat.Jpeg,     // Convert PDF pages to Jpeg
    Dpi = 150,                     // DPI resolution
    Quality = 80,                  // JPEG compression quality (ignored for PNG)
    Password = "optionalPassword"  // Password if the source PDF is encrypted
};

// Option 1: Stream-Based
using var source = File.OpenRead("input.pdf");
var imageStreams = await pdfService.ConvertToImagesAsync(source, options);

// Option 2: File-Path Based
await pdfService.ConvertToImagesAsync("input.pdf", "images_folder", "page_{0}.jpg", options);
```

### 🖼️ Image to PDF Conversion
Compile multiple image files/streams back into a single PDF document.

```csharp
var options = new ImageToPdfOptions 
{ 
    AutoPageSize = true,           // Resize pages to fit individual images' dimensions
    Margin = 0                     // Page margins in points (1 inch = 72 points)
};

// Option 1: Stream-Based
using var img1 = File.OpenRead("img1.png");
using var img2 = File.OpenRead("img2.png");
using var pdfStream = await pdfService.ConvertToPdfAsync(new[] { img1, img2 }, options);

// Option 2: File-Path Based
var imagePaths = new[] { "img1.png", "img2.png" };
await pdfService.ConvertToPdfAsync(imagePaths, "output.pdf", options);
```

### 📝 Text to PDF Conversion
Convert plain text to a formatted PDF. Supports page-break characters (`\f`).

```csharp
string text = "This is Page 1\fThis is Page 2";
var options = new TextToPdfOptions { FontName = "Helvetica", FontSize = 12, Margin = 36 };

// Option 1: Stream-Based
using var pdfStream = await pdfService.ConvertTextToPdfAsync(text, options);

// Option 2: File-Path Based
await pdfService.ConvertTextToPdfAsync(text, "output.pdf", options);
```

### 📝 PDF to Text Extraction
Extract layout-accurate raw text from a PDF.

```csharp
// Option 1: Stream-Based
using var source = File.OpenRead("input.pdf");
string text = await pdfService.ConvertToTextAsync(source);

// Option 2: File-Path Based
string fileText = await pdfService.ConvertToTextAsync("input.pdf");
```

### 🔍 PDF OCR (Tesseract Engine)
Perform OCR on a scanned image PDF. Can extract plain text or export a searchable PDF stream containing embedded invisible text layers.

> [!IMPORTANT]
> **Tesseract Language Files (.traineddata)**
> - To run OCR, you must download the relevant Tesseract language files (`.traineddata` files, e.g. `eng.traineddata` for English).
> - You can download these files from: **[tesseract-ocr/tessdata_best](https://github.com/tesseract-ocr/tessdata_best)**
> - Place them in a directory (e.g., `tessdata`) and specify its path in `OcrOptions.TessDataPath`.
> - If no path is specified, the library checks the `TESSDATA_PREFIX` environment variable or searches for a directory named `tessdata` in your application base directory.

```csharp
using var source = File.OpenRead("scanned.pdf");
var result = await pdfService.OcrAsync(source, new OcrOptions
{
    Language = "eng", // Language dataset code (e.g. "eng", "tur", "eng+tur")
    Mode = OcrMode.SearchablePdf, // OCR and generate text-searchable PDF
    Dpi = 150,                    // Image DPI rendering before OCR
    TessDataPath = "/usr/share/tesseract-ocr/5/tessdata", // Path to folder containing .traineddata files
    Password = "optionalPassword" // Password if the source PDF is encrypted
});

Console.WriteLine($"Mean Confidence: {result.Confidence:P2}");
Console.WriteLine($"Extracted Text: {result.Text}");

if (result.SearchablePdfStream != null)
{
    using var output = File.Create("searchable.pdf");
    await result.SearchablePdfStream.CopyToAsync(output);
}
```

### ✍️ PDF Metadata Editing
Read and write document properties.

```csharp
// Option 1: Read/Write via Streams
using var source = File.OpenRead("input.pdf");
var metadata = await pdfService.GetMetadataAsync(source, "optionalPassword");
Console.WriteLine($"Title: {metadata.Title}, Author: {metadata.Author}, Producer: {metadata.Producer}");

var newMeta = new PdfMetadata 
{ 
    Title = "New Title", 
    Author = "Antigravity",
    Subject = "PDF Processing Guide",
    Keywords = "pdf, csharp, smartpdfkit",
    Creator = "My App",
    CreationDate = DateTime.Now,
    ModificationDate = DateTime.Now
};
using var updatedStream = await pdfService.SetMetadataAsync(source, newMeta, "optionalPassword");

// Option 2: Write via File Paths
await pdfService.SetMetadataAsync("input.pdf", "output.pdf", newMeta, "optionalPassword");
```

### 🔒 PDF Encryption & Decryption
Secure a PDF using User/Owner passwords and restrict usage permissions.

```csharp
var protectOptions = new ProtectionOptions
{
    UserPassword = "user123",  // Password needed to open/view the file
    OwnerPassword = "owner123", // Password needed to modify permissions
    Encryption = PdfEncryption.Aes256, // Default is Aes128, which older readers also support
    PermitPrint = true,
    PermitModify = false,
    PermitCopy = false
};

// Option 1: Stream-Based
using var source = File.OpenRead("input.pdf");
using var protectedStream = await pdfService.ProtectAsync(source, protectOptions);
using var decryptedStream = await pdfService.UnprotectAsync(protectedStream, "owner123");

// Option 2: File-Path Based
await pdfService.ProtectAsync("input.pdf", "protected.pdf", protectOptions);
await pdfService.UnprotectAsync("protected.pdf", "decrypted.pdf", "owner123");
```

### 🎨 Text Watermarking
Apply semi-transparent, rotated text watermarks over the pages of a PDF.

```csharp
var options = new WatermarkOptions
{
    Text = "INTERNAL ONLY",
    FontName = "Helvetica",
    FontSize = 40,
    Opacity = 0.25,                // 25% opacity (0.0 to 1.0)
    Rotation = 45,                 // Rotation angle in degrees
    Password = "optionalPassword"  // Password if the source PDF is encrypted
};

// Option 1: Stream-Based
using var source = File.OpenRead("input.pdf");
using var watermarkedStream = await pdfService.AddWatermarkAsync(source, options);

// Option 2: File-Path Based
await pdfService.AddWatermarkAsync("input.pdf", "watermarked.pdf", options);
```

### 📂 Page Extraction
Extract specific page indices into a new, smaller PDF document.

```csharp
var pagesToExtract = new[] { 1, 3 }; // Extracts page 1 and page 3

// Option 1: Stream-Based
using var source = File.OpenRead("input.pdf");
using var extractedStream = await pdfService.ExtractPagesAsync(source, pagesToExtract);

// Option 2: File-Path Based
await pdfService.ExtractPagesAsync("input.pdf", "extracted.pdf", pagesToExtract);
```

### 🔗 Fluent Builder API (`SmartPdfEditor`)
Queue and execute multiple actions in a clean, readable pipeline.

```csharp
using SmartPdfKit.Builder;

var cropOptions = new CropOptions { Left = 5, Top = 5, Right = 5, Bottom = 5, UsePercentage = true };

// Option 1: Stream-Based (Input & Output Streams)
using var source = File.OpenRead("input.pdf");
using var editor = SmartPdfEditor.Open(source, pdfService);
using var resultStream = await editor
    .Rotate(180)
    .Crop(cropOptions)
    .Compress()
    .SaveAsync(); // Returns optimized output stream

// Option 2: File-Path Based
using var editorPath = SmartPdfEditor.Open("input.pdf", pdfService);
await editorPath
    .Rotate(180)
    .Crop(cropOptions)
    .Compress()
    .SaveAsync("fluent_output.pdf"); // Saves directly to disk
```

Available steps: `Rotate`, `Crop`, `RemovePages`, `ExtractPages`, `Compress`, `AddWatermark`, `SetMetadata`, `Protect` and `Unprotect`. The stream returned by `SaveAsync()` belongs to you; it stays open when the editor is disposed.

---

## Error Handling

Invalid arguments, such as a rotation that is not a multiple of 90 or a negative crop margin, throw an `ArgumentException` before any work starts. Problems with the document throw an exception that inherits from `PdfKitException`:

- **`PdfProcessingException`**: An operation failed, for example because the file is corrupt, the password is missing or wrong, a page number or range is outside the document, or all pages would be removed.
- **`PdfParsingException`**: Text could not be extracted from the document.
- **`PdfOcrException`**: The Tesseract libraries or language files (`.traineddata`) were not found, or recognition failed.

```csharp
try
{
    await pdfService.RemovePagesAsync("input.pdf", "output.pdf", new[] { 99 });
}
catch (PdfProcessingException ex)
{
    Console.WriteLine($"Processing error: {ex.Message}"); // The document has no page 99
}
catch (PdfKitException ex)
{
    Console.WriteLine($"Toolkit error: {ex.Message}");
}
```

---

## Processing Untrusted PDFs

The latest stable PdfPig release (0.1.16) can run into endless recursion on specially crafted PDFs. The resulting stack overflow ends the whole process and cannot be caught. Only **text extraction** (`ConvertToTextAsync`) is affected.

PdfPig has fixed this in its 0.1.17 preview builds. Until 0.1.17 is released, choose one of these if you extract text from files of unknown origin:
- Run the extraction in a separate worker process.
- Reference a PdfPig 0.1.17 preview package directly in your application. NuGet then uses it instead of 0.1.16.

---

## API Configuration & Options Reference

### 🗜️ CompressOptions
| Property | Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `CompressContentStreams` | `bool` | `true` | Compress page text content streams using FlateDecode. |
| `ImageQuality` | `int?` | `75` | JPEG quality (1-100) for re-compressing gray and RGB images. Null or 0 skips image compression. |
| `MaxImageDimension` | `int` | `1000` | Downscales images larger than this width/height in pixels when they are re-compressed. 0 means no limit. |
| `RemoveMetadata` | `bool` | `false` | Strips document information, XMP metadata, private application data, and page thumbnails. |
| `Password` | `string?` | `null` | Optional password for opening encrypted/protected PDFs. |

### 📐 CropOptions
| Property | Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `Left` | `double` | `0` | Margin to cut off at the left of the displayed page. |
| `Top` | `double` | `0` | Margin to cut off at the top of the displayed page. |
| `Right` | `double` | `0` | Margin to cut off at the right of the displayed page. |
| `Bottom` | `double` | `0` | Margin to cut off at the bottom of the displayed page. |
| `UsePercentage` | `bool` | `false` | If true, margins are percentages (0-100) of the page size; if false, they are points. |
| `Password` | `string?` | `null` | Optional password to decrypt the source PDF. |

### ✂️ SplitOptions
| Property | Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `Mode` | `SplitMode` | `SplitAll` | Split strategy: `SplitAll`, `SplitFixedSize`, or `SplitByRanges`. |
| `Ranges` | `string?` | `null` | Target page ranges (e.g. `"1-3, 5, 8-10"`), used when `Mode` is `SplitByRanges`. A range may end after the last page, but must start inside the document. |
| `PageInterval` | `int` | `1` | Number of pages per split file, used when `Mode` is `SplitFixedSize`. |
| `Password` | `string?` | `null` | Optional password to decrypt the source PDF. |

### 🔍 OcrOptions
| Property | Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `Language` | `string` | `"eng"` | Tesseract language code (e.g. `"eng"`, `"tur"`, or combined like `"eng+tur"`). |
| `TessDataPath` | `string?` | `null` | Custom directory path where `.traineddata` files are stored. |
| `Mode` | `OcrMode` | `TextOnly` | Mode of operation: `TextOnly` (extract text only) or `SearchablePdf` (generate PDF with OCR text overlay). |
| `Dpi` | `int` | `150` | DPI at which PDF pages are rendered prior to OCR. |
| `Password` | `string?` | `null` | Optional password to decrypt the source PDF. |

### 🖼️ ImageConversionOptions
| Property | Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `Format` | `ImageFormat` | `Png` | Target image format: `Png` or `Jpeg`. |
| `Dpi` | `int` | `150` | Resolution for rendering PDF pages. |
| `Quality` | `int` | `80` | JPEG compression quality (0-100); ignored for PNG. |
| `Password` | `string?` | `null` | Optional password to decrypt the source PDF. |

### 🖼️ ImageToPdfOptions
| Property | Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `Margin` | `double` | `0` | Margin around the image in points (1 inch = 72 points). |
| `AutoPageSize` | `bool` | `true` | If true, PDF pages will resize to match original image dimensions. If false, standard A4 is used. |

### 📝 TextToPdfOptions
| Property | Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `FontName` | `string` | `"Helvetica"` | Name of an installed TrueType font. A similar font is used if it is not installed. |
| `FontSize` | `double` | `12` | Font size in points. |
| `Margin` | `double` | `36` | Page margins in points. |

### 🎨 WatermarkOptions
| Property | Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `Text` | `string` | `"CONFIDENTIAL"` | Watermark text content. |
| `FontName` | `string` | `"Helvetica"` | Name of an installed TrueType font. A similar font is used if it is not installed. |
| `FontSize` | `double` | `48` | Font size in points. |
| `Opacity` | `double` | `0.3` | Text opacity from `0.0` (fully transparent) to `1.0` (fully opaque). |
| `Rotation` | `double` | `45` | Angle of text rotation in degrees. |
| `Password` | `string?` | `null` | Optional password to decrypt the source PDF. |

### 🔒 ProtectionOptions
| Property | Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `UserPassword` | `string?` | `null` | Password required to open and view the PDF. |
| `OwnerPassword` | `string?` | `null` | Password required to change permissions or decrypt the document. At least one of the two passwords is required. |
| `Encryption` | `PdfEncryption` | `Aes128` | Encryption algorithm: `Aes128` or `Aes256`. |
| `PermitPrint` | `bool` | `true` | Allow printing of the PDF. |
| `PermitModify` | `bool` | `true` | Allow modifying the PDF, including inserting, deleting and rotating pages. |
| `PermitCopy` | `bool` | `true` | Allow content copying and extraction. |

### ✍️ PdfMetadata
| Property | Type | Description |
| :--- | :--- | :--- |
| `Title` | `string?` | Document title. |
| `Author` | `string?` | Document author. |
| `Subject` | `string?` | Document subject. |
| `Keywords` | `string?` | Document keywords. |
| `Creator` | `string?` | Creator application. |
| `Producer` | `string?` | PDF engine/producer. |
| `CreationDate` | `DateTime?` | Creation date. |
| `ModificationDate` | `DateTime?` | Last modification date. |

---

## Performance Recommendations

1. **Reuse the service**: `IPdfService` is thread-safe and registered as a singleton. One instance can serve concurrent requests.
2. **Plan for memory**: Documents are processed in memory, and `ConvertToImagesAsync` returns all pages at once. For large documents, limit how many run at the same time.
3. **Choose the DPI carefully**: Doubling the `Dpi` takes four times the memory per page. 150 to 300 DPI is enough for OCR.
4. **Dispose results**: Dispose returned streams, and wrap `OcrResult` in a `using` block, because searchable PDFs contain a stream.
5. **Fonts**: Installed TrueType fonts are indexed once per process, when text is first drawn. In containers, install the fonts you need.

---

## License

This project is licensed under the **MIT License**.
