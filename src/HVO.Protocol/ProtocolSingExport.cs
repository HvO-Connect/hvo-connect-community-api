using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf.Signatures;
using HVO.Domain;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf.Annotations;
using QuestPDF.Fluent;

namespace HVO.Protocol;

public class ProtocolSingExport
{
    public static byte[] ExportSignedProtocol(TemplateModel templateModel, ProtocolModel protocolModel, string fullNameOfUser, string[] userGroups, string outputPath)
    {

        var document = ProtocolExport.ExportProtocol(templateModel, protocolModel, fullNameOfUser, userGroups);
        var pdfBytes = document.GeneratePdf();

        // Temporäre Datei für das unsignierte PDF
        var tempPath = Path.GetTempFileName() + ".pdf";

        try
        {
            File.WriteAllBytes(tempPath, pdfBytes);

            // PDF laden und signieren
            var doc = PdfReader.Open(tempPath, PdfDocumentOpenMode.Modify);

            // Koordinaten des Signaturfelds (von links-oben)
            var page = doc.Pages[0];
            var gfx = XGraphics.FromPdfPage(page);
            // Positioniere das Signaturfeld am unteren Rand der Seite
            var pageHeight = page.Height;
            var pdfPos = new XPoint(50, pageHeight - 100);

            var sigOpts = new DigitalSignatureOptions
            {
                ContactInfo = fullNameOfUser,
                Location = "Digital",
                Reason = "Protokoll Freigabe",
                Rectangle = new XRect(pdfPos.X, pdfPos.Y, 250, 80),
                AppearanceHandler = new SignatureAppearanceHandler()
            };

            var _ = DigitalSignatureHandler.ForDocument(
                doc,
                new PdfSharpDefaultSigner(GetCertificate(), PdfMessageDigestType.SHA256),
                sigOpts);

            doc.Save(outputPath);
            doc.Close();
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
        return File.ReadAllBytes(outputPath);
    }

    static X509Certificate2 GetCertificate()
    {
        var certPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sign_cert.pfx");
        if (!File.Exists(certPath))
        {
            var certPem = Environment.GetEnvironmentVariable("SIGN_CERT_PEM");
            var keyPem = Environment.GetEnvironmentVariable("SIGN_KEY_PEM");

            if (string.IsNullOrEmpty(certPem) || string.IsNullOrEmpty(keyPem))
            {
                throw new InvalidOperationException("Zertifikat und Schlüssel müssen in den Umgebungsvariablen SIGN_CERT_PEM und SIGN_KEY_PEM gesetzt sein.");
            }

            // Bereinige Escape-Sequenzen und Anführungszeichen
            certPem = certPem.Trim('"').Replace("\\n", "\n");
            keyPem = keyPem.Trim('"').Replace("\\n", "\n");

            if(certPem.StartsWith("-----BEGIN CERTIFICATE-----") && keyPem.StartsWith("-----BEGIN"))
            {
                // PEM-Zertifikat und -Schlüssel direkt verwenden
                var cert = SaveCertificate(certPem, keyPem);
            }
            else if(File.Exists(certPem) && File.Exists(keyPem))
            {
                // Lese Zertifikat und Schlüssel aus Dateien
                certPem = File.ReadAllText(certPem);
                keyPem = File.ReadAllText(keyPem);
                var cert = SaveCertificate(certPem, keyPem);
            }
            else
            {
                throw new InvalidOperationException("Ungültiges Zertifikatformat oder Dateien nicht gefunden.");
            }
        }

        var password = Environment.GetEnvironmentVariable("SIGN_CERT_PASSWORD") ?? "";
        return new X509Certificate2(certPath, password,
            X509KeyStorageFlags.Exportable | X509KeyStorageFlags.PersistKeySet);
    }

    static X509Certificate2 GetPemCertificate(string certPem, string keyPem)
    {
        try
        {
            // Kombiniere Zertifikat und Schlüssel für X509Certificate2.CreateFromPem
            return X509Certificate2.CreateFromPem(certPem, keyPem);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Fehler beim Laden des PEM-Zertifikats: {ex.Message}", ex);
        }
    }

    static X509Certificate2 SaveCertificate(string certPem, string keyPem)
    {
        var cert = GetPemCertificate(certPem, keyPem);
        var certPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sign_cert.pfx");
        // Speichere das Zertifikat als PFX-Datei
        var password = Environment.GetEnvironmentVariable("SIGN_CERT_PASSWORD") ?? "";
        var pfxBytes = cert.Export(X509ContentType.Pfx, password);
        File.WriteAllBytes(certPath, pfxBytes);
        return cert;

    }

    class SignatureAppearanceHandler : IAnnotationAppearanceHandler
    {
        public void DrawAppearance(XGraphics gfx, XRect rect)
        {
            // Hintergrund zeichnen
            gfx.DrawRectangle(XBrushes.LightBlue, rect);

            // Schwarzen Rahmen zeichnen
            gfx.DrawRectangle(new XPen(XColors.Black, 2), rect);

            // Text für die Signatur
            var text = "Digital signiert";

            XFont? font = null;
            try
            {
                // Verwende Standard-PostScript-Schriften, die in PDF-Viewer/Renderer verfügbar sind.
                // Diese benötigen keine benutzerdefinierten Font-Resolver und funktionieren in Minimal-Containern.
                font = new XFont("Helvetica", 10, XFontStyleEx.Bold);
            }
            catch
            {
                try
                {
                    // Fallback auf Times-Roman (ebenfalls Standard)
                    font = new XFont("Times-Roman", 10, XFontStyleEx.Bold);
                }
                catch
                {
                    font = null;
                }
            }

            if (font != null)
            {
                var textSize = gfx.MeasureString(text, font);
                var textPos = new XPoint(rect.X + (rect.Width - textSize.Width) / 2, rect.Y + rect.Height / 2 + textSize.Height / 2);
                // Text zeichnen
                gfx.DrawString(text, font, XBrushes.Black, textPos);
            }
            else
            {
                // Sehr simpler Fallback ohne Font-Messung: zeichne Text mit minimaler Angabe
                try
                {
                    gfx.DrawString(text, new XFont("Helvetica", 8), XBrushes.Black, new XPoint(rect.X + 10, rect.Y + rect.Height / 2));
                }
                catch
                {
                    // Wenn alles fehlschlägt: ignoriere Text (keine weitere Ausnahme werfen)
                }
            }

            // Zusätzliche Linie für visuelle Trennung
            gfx.DrawLine(new XPen(XColors.DarkBlue, 1),
                rect.X + 10, rect.Y + rect.Height * 0.7,
                rect.X + rect.Width - 10, rect.Y + rect.Height * 0.7);
        }
    }
}
