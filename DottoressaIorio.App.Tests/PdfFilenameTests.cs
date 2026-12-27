using System.Net.Http.Headers;
using DottoressaIorio.App.Middleware;

namespace DottoressaIorio.App.Tests;

[Trait("Category", "Unit")]
public class PdfFilenameTests
{
    [Theory]
    [InlineData("Anna_Rossi.pdf", "Anna_Rossi.pdf")]
    [InlineData("Nicolò D'Amico.pdf", "Nicolò D'Amico.pdf")]
    [InlineData("Élodie QA_D’Ángelo_東京.pdf", "Élodie QA_D’Ángelo_東京.pdf")]
    [InlineData("A/B\\C:D\"E*F?G<H>I|J\r\nK\0L.pdf", "A_B_C_D_E_F_G_H_I_J__K_L.pdf")]
    public void InlineDisposition_EncodesSafeFilename(string input, string expected)
    {
        var header = PdfEndpointsExtensions.InlinePdfDisposition(input).ToString();
        Assert.All(header, c => Assert.InRange(c, ' ', '~'));
        Assert.Contains("filename*=UTF-8''", header, StringComparison.OrdinalIgnoreCase);
        var parsed = ContentDispositionHeaderValue.Parse(header);
        Assert.Equal("inline", parsed.DispositionType);
        Assert.Equal(expected, parsed.FileNameStar);
        var fallback = parsed.FileName?.Trim('"');
        Assert.EndsWith(".pdf", fallback);
        if (expected.All(char.IsAscii)) Assert.Equal(expected, fallback);
    }
}
