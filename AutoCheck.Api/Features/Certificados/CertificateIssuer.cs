// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

// AutoCheck academic prototype, SRS 1.1; RF-CER-01/02, PA-06/07, EE-03/06.
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using AutoCheck.Api.Features.Certificados.Common;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Signatures;
using QRCoder;

namespace AutoCheck.Api.Features.Certificados;

public static class CertificateManifest
{
    // Restricted RFC 8785 schema: ASCII keys/values, UUID strings, UTC strings and bounded integers.
    // Ordinal key ordering and integer JSON serialization are canonical for every allowed field.
    public static string Create(Certificate c, Inspection i) => JsonSerializer.Serialize(new SortedDictionary<string, object>(StringComparer.Ordinal) { ["versionEsquema"] = "1", ["certificadoId"] = c.Id.ToString(), ["inspeccionId"] = i.Id.ToString(), ["vehiculoId"] = i.VehicleId.ToString(), ["centroId"] = i.CenterId.ToString(), ["inspectorId"] = i.InspectorId.ToString(), ["cierreUtc"] = i.Closed!.Value.UtcDateTime.ToString("O"), ["emisionUtc"] = c.Issued.UtcDateTime.ToString("O"), ["resultado"] = i.Result!, ["L"] = i.Minor, ["Md"] = i.Medium, ["G"] = i.Serious, ["M"] = i.MaxMinor, ["versionReglas"] = i.RuleVersion });
}

public interface IAcademicPdf
{
    Task<byte[]> Create(Certificate certificate, Inspection inspection, CancellationToken ct);
}

public sealed class AcademicFontResolver : IFontResolver
{
    public byte[] GetFont(string faceName) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "NotoSans-Regular.ttf"));
    public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) => new("NotoSans");
}

public sealed class AcademicPdf(IConfiguration config) : IAcademicPdf
{
    private static readonly object FontLock = new();
    private static readonly TimeZoneInfo RdZone = ResolveRdTimeZone();
    private static readonly CultureInfo EsCulture = CultureInfo.GetCultureInfo("es-DO");

    // Restrained institutional print palette (Swiss / ITV official certificate style).
    private static readonly XColor Ink = XColor.FromArgb(0x14, 0x1A, 0x24);
    private static readonly XColor Navy = XColor.FromArgb(0x0E, 0x24, 0x42);
    private static readonly XColor Slate = XColor.FromArgb(0x4A, 0x55, 0x65);
    private static readonly XColor Muted = XColor.FromArgb(0x6E, 0x77, 0x85);
    private static readonly XColor RuleStrong = XColor.FromArgb(0x0E, 0x24, 0x42);
    private static readonly XColor RuleLight = XColor.FromArgb(0xC9, 0xD1, 0xDC);
    private static readonly XColor RuleHair = XColor.FromArgb(0xE3, 0xE7, 0xEE);
    private static readonly XColor PaperTint = XColor.FromArgb(0xF6, 0xF7, 0xF9);
    private static readonly XColor StampGreen = XColor.FromArgb(0x14, 0x5A, 0x36);
    private static readonly XColor WarnAmber = XColor.FromArgb(0x7A, 0x4B, 0x00);
    private static readonly XColor DangerRed = XColor.FromArgb(0x8B, 0x1E, 0x1E);

    private sealed record PdfFonts(
        XFont Wordmark, XFont Title, XFont Section, XFont Label, XFont ValueLg,
        XFont ValueMd, XFont Body, XFont Small, XFont Micro, XFont Stamp)
    {
        public static PdfFonts Create() => new(
            new("Noto Sans", 16), new("Noto Sans", 15.5), new("Noto Sans", 7.6), new("Noto Sans", 6.2),
            new("Noto Sans", 12), new("Noto Sans", 9.6), new("Noto Sans", 8.2), new("Noto Sans", 7.2),
            new("Noto Sans", 6.1), new("Noto Sans", 8.8));
    }

    private static TimeZoneInfo ResolveRdTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("America/Santo_Domingo");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.CreateCustomTimeZone("RD", TimeSpan.FromHours(-4), "Santo Domingo", "Santo Domingo");
        }
    }

    private static string FormatRd(DateTimeOffset? value) =>
        value is null ? "—" : TimeZoneInfo.ConvertTime(value.Value, RdZone).ToString("dd/MM/yyyy HH:mm", EsCulture) + " (AST)";

    private static string GetString(JsonElement root, string property, string fallback = "—") =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    private static string FitText(XGraphics g, string text, XFont font, double maxWidth)
    {
        if (string.IsNullOrEmpty(text) || g.MeasureString(text, font).Width <= maxWidth)
        {
            return text;
        }

        const string ellipsis = "...";
        var length = text.Length;
        while (length > 1 && g.MeasureString(text[..length] + ellipsis, font).Width > maxWidth)
        {
            length--;
        }

        return text[..length] + ellipsis;
    }

    private static List<string> WrapText(XGraphics g, string text, XFont font, double maxWidth, int maxLines)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : $"{current} {word}";
            if (g.MeasureString(candidate, font).Width <= maxWidth)
            {
                current = candidate;
                continue;
            }

            if (current.Length > 0)
            {
                lines.Add(current);
                if (lines.Count == maxLines)
                {
                    lines[^1] = FitText(g, lines[^1] + " " + word, font, maxWidth);
                    return lines;
                }
            }

            current = FitText(g, word, font, maxWidth);
        }

        if (current.Length > 0 && lines.Count < maxLines)
        {
            lines.Add(current);
        }

        return lines;
    }

    private static void DrawCell(XGraphics g, PdfFonts f, double x, double y, double w, double h, string label, string value, XFont valueFont, XColor? valueColor = null, XColor? bg = null)
    {
        if (bg.HasValue)
        {
            g.DrawRectangle(new XSolidBrush(bg.Value), x, y, w, h);
        }

        g.DrawRectangle(new XPen(RuleLight, 0.55), x, y, w, h);
        g.DrawString(label, f.Label, new XSolidBrush(Muted), new XPoint(x + 7, y + 11));
        g.DrawString(FitText(g, value, valueFont, w - 14), valueFont, new XSolidBrush(valueColor ?? Ink), new XPoint(x + 7, y + h - 8));
    }

    private static void DrawSectionHeading(XGraphics g, PdfFonts f, double x, double y, double w, string number, string title)
    {
        g.DrawString($"{number}   {title}", f.Section, new XSolidBrush(Navy), new XPoint(x, y));
        g.DrawLine(new XPen(RuleStrong, 0.8), x, y + 4.5, x + w, y + 4.5);
    }

    private static void DrawLetterhead(XGraphics g, PdfFonts f, double x, double y, double w, Certificate cert, Inspection insp)
    {
        // Minimal geometric mark (institutional emblem, flat print ink).
        g.DrawRectangle(new XPen(Navy, 1.4), x, y + 2, 34, 34);
        g.DrawRectangle(new XPen(Navy, 0.5), x + 4, y + 6, 26, 26);
        g.DrawLines(new XPen(Navy, 1.6), [
            new XPoint(x + 10, y + 20),
            new XPoint(x + 15, y + 25),
            new XPoint(x + 24, y + 13),
        ]);

        g.DrawString("AUTOCHECK", f.Wordmark, new XSolidBrush(Navy), new XPoint(x + 44, y + 18));
        g.DrawString("INSPECCION TECNICA VEHICULAR  ·  REPUBLICA DOMINICANA", f.Micro, new XSolidBrush(Slate), new XPoint(x + 44, y + 29));
        g.DrawString("Instituto Tecnologico de Santo Domingo (INTEC) · Prototipo academico", f.Micro, new XSolidBrush(Muted), new XPoint(x + 44, y + 38));

        // Right-aligned ruled document control box (like ISO/TÜV/ITV forms).
        const double boxW = 220d;
        var bx = x + w - boxW;
        DrawCell(g, f, bx, y - 2, boxW, 29, "N.o DE CERTIFICADO", cert.Id.ToString().ToUpperInvariant(), f.Micro, Ink, PaperTint);
        DrawCell(g, f, bx, y + 27, boxW * 0.58, 29, "FECHA DE EMISION", FormatRd(cert.Issued), f.Small, Ink, null);
        DrawCell(g, f, bx + boxW * 0.58, y + 27, boxW * 0.42, 29, "NORMA", $"REGLAS {insp.RuleVersion} / v1", f.Small, Ink, null);

        // Classic double rule below letterhead.
        var ruleY = y + 66;
        g.DrawLine(new XPen(RuleStrong, 1.6), x, ruleY, x + w, ruleY);
        g.DrawLine(new XPen(RuleLight, 0.5), x, ruleY + 3, x + w, ruleY + 3);
    }

    private static void DrawTitleAndVerdict(XGraphics g, PdfFonts f, double x, double y, double w, string result)
    {
        g.DrawString("CERTIFICADO DE CONFORMIDAD TECNICA", f.Label, new XSolidBrush(Slate), new XPoint(x, y));
        g.DrawString("Certificado de Inspeccion Tecnica Vehicular", f.Title, new XSolidBrush(Navy), new XPoint(x, y + 19));
        g.DrawString("Registro oficial de resultado de evaluacion tecnico-mecanica emitida bajo las reglas vigentes.", f.Small, new XSolidBrush(Muted), new XPoint(x, y + 33));

        // Restrained rectangular ink stamp for verdict (no rounded pastel pill).
        const double sw = 122d;
        const double sh = 32d;
        var sx = x + w - sw;
        var sy = y + 2;
        g.DrawRectangle(new XPen(StampGreen, 1.5), sx, sy, sw, sh);
        g.DrawRectangle(new XPen(StampGreen, 0.5), sx + 3, sy + 3, sw - 6, sh - 6);
        g.DrawString(result.ToUpperInvariant(), f.Stamp, new XSolidBrush(StampGreen), new XRect(sx, sy + 2, sw, sh - 4), XStringFormats.Center);
    }

    private static void DrawVehicleAndCenter(XGraphics g, PdfFonts f, double x, double y, double w,
        JsonElement vehicleRoot, JsonElement centerRoot, Inspection insp)
    {
        var plate = GetString(vehicleRoot, "matricula");
        var vin = GetString(vehicleRoot, "vin");
        var year = vehicleRoot.TryGetProperty("anio", out var yEl) && yEl.TryGetInt32(out var yr) ? yr.ToString(CultureInfo.InvariantCulture) : "—";
        var centerName = GetString(centerRoot, "nombre");
        var centerAddress = GetString(centerRoot, "direccion", "Direccion no registrada");

        DrawSectionHeading(g, f, x, y, w, "01", "IDENTIFICACION DEL VEHICULO");
        var r1Y = y + 9;
        var plateW = w * 0.34;
        var vinW = w * 0.49;
        var yearW = w - plateW - vinW;
        DrawCell(g, f, x, r1Y, plateW, 40, "MATRICULA / PLACA", plate, f.ValueLg, Navy, PaperTint);
        DrawCell(g, f, x + plateW, r1Y, vinW, 40, "NUMERO DE IDENTIFICACION VEHICULAR (VIN)", vin, f.ValueMd);
        DrawCell(g, f, x + plateW + vinW, r1Y, yearW, 40, "ANO", year, f.ValueMd);

        var s2Y = r1Y + 56;
        DrawSectionHeading(g, f, x, s2Y, w, "02", "ESTACION DE INSPECCION Y REFERENCIA");
        var r2Y = s2Y + 9;
        var c1W = w * 0.42;
        var c2W = w * 0.33;
        var c3W = w - c1W - c2W;
        DrawCell(g, f, x, r2Y, c1W, 38, "CENTRO AUTORIZADO", centerName, f.ValueMd, Navy, PaperTint);
        DrawCell(g, f, x + c1W, r2Y, c2W, 38, "CIERRE DE INSPECCION", FormatRd(insp.Closed), f.Small);
        DrawCell(g, f, x + c1W + c2W, r2Y, c3W, 38, "VERSION DE REGLAS", insp.RuleVersion, f.Small);

        var r3Y = r2Y + 38;
        DrawCell(g, f, x, r3Y, w * 0.62, 32, "DIRECCION DEL CENTRO", centerAddress, f.Small, Slate);
        DrawCell(g, f, x + w * 0.62, r3Y, w * 0.38, 32, "ID DE INSPECCION", insp.Id.ToString(), f.Micro, Slate);
    }

    private static void DrawSummaryLedger(XGraphics g, PdfFonts f, double x, double y, double w, Inspection insp)
    {
        DrawSectionHeading(g, f, x, y, w, "03", "RESUMEN DE EVALUACION TECNICA");
        var ty = y + 9;
        var colW = w / 5;
        DrawCell(g, f, x, ty, colW, 36, "DEFECTOS LEVES (L)", insp.Minor.ToString(CultureInfo.InvariantCulture), f.ValueLg, Ink, PaperTint);
        DrawCell(g, f, x + colW, ty, colW, 36, "LIMITE LEVES (M)", insp.MaxMinor.ToString(CultureInfo.InvariantCulture), f.ValueLg, Slate);
        DrawCell(g, f, x + colW * 2, ty, colW, 36, "MEDIANOS (Md)", insp.Medium.ToString(CultureInfo.InvariantCulture), f.ValueLg, insp.Medium > 0 ? WarnAmber : Ink);
        DrawCell(g, f, x + colW * 3, ty, colW, 36, "GRAVES (G)", insp.Serious.ToString(CultureInfo.InvariantCulture), f.ValueLg, insp.Serious > 0 ? DangerRed : Ink);
        DrawCell(g, f, x + colW * 4, ty, colW, 36, "DICTAMEN FINAL", (insp.Result ?? "Aprobado").ToUpperInvariant(), f.ValueMd, StampGreen, PaperTint);
    }

    private static double DrawDefectsTable(XGraphics g, PdfFonts f, double x, double y, double w, JsonElement defectsRoot)
    {
        DrawSectionHeading(g, f, x, y, w, "04", "RELACION DE DEFECTOS OBSERVADOS");
        var thY = y + 10;
        g.DrawRectangle(new XSolidBrush(PaperTint), x, thY, w, 20);
        g.DrawLine(new XPen(RuleLight, 0.7), x, thY + 20, x + w, thY + 20);

        double[] colX = [x + 6, x + 28, x + 114, x + 200, x + 260, x + 294];
        double[] colW = [18, 82, 82, 56, 30, w - 300];
        string[] headers = ["N.o", "CATEGORIA", "SUBCATEGORIA", "SEVERIDAD", "CANT.", "DESCRIPCION"];
        for (var hi = 0; hi < headers.Length; hi++)
        {
            g.DrawString(headers[hi], f.Label, new XSolidBrush(Navy), new XPoint(colX[hi], thY + 13));
        }

        var items = defectsRoot.ValueKind == JsonValueKind.Array ? defectsRoot.EnumerateArray().ToList() : [];
        var rowY = thY + 20;
        if (items.Count == 0)
        {
            g.DrawLine(new XPen(RuleHair, 0.6), x, rowY + 26, x + w, rowY + 26);
            g.DrawString("No se registraron defectos durante la inspeccion tecnica.", f.Body, new XSolidBrush(Slate), new XRect(x + 6, rowY, w - 12, 26), XStringFormats.CenterLeft);
            return rowY + 26;
        }

        const int maxVisible = 6;
        for (var idx = 0; idx < Math.Min(items.Count, maxVisible); idx++)
        {
            DrawDefectRow(g, f, x, rowY, w, colX, colW, idx, items[idx]);
            rowY += 22;
        }

        if (items.Count > maxVisible)
        {
            g.DrawLine(new XPen(RuleLight, 0.5), x, rowY + 18, x + w, rowY + 18);
            g.DrawString($"+ {items.Count - maxVisible} defecto(s) adicional(es) registrado(s) en el sistema.", f.Small, new XSolidBrush(Slate), new XPoint(x + 6, rowY + 12));
            rowY += 18;
        }

        return rowY;
    }

    private static void DrawDefectRow(XGraphics g, PdfFonts f, double x, double rowY, double w, double[] colX, double[] colW, int idx, JsonElement defect)
    {
        if (idx % 2 == 1)
        {
            g.DrawRectangle(new XSolidBrush(PaperTint), x, rowY, w, 22);
        }

        g.DrawLine(new XPen(RuleHair, 0.5), x, rowY + 22, x + w, rowY + 22);
        var sev = GetString(defect, "severidad");
        var qty = defect.TryGetProperty("cantidad", out var qEl) && qEl.TryGetInt32(out var qVal) ? qVal.ToString(CultureInfo.InvariantCulture) : "1";
        var sevColor = sev switch
        {
            "Grave" => DangerRed,
            "Mediano" => WarnAmber,
            _ => Slate,
        };

        g.DrawString((idx + 1).ToString("00", CultureInfo.InvariantCulture), f.Small, new XSolidBrush(Muted), new XPoint(colX[0], rowY + 14));
        g.DrawString(FitText(g, GetString(defect, "categoria"), f.Small, colW[1]), f.Small, new XSolidBrush(Ink), new XPoint(colX[1], rowY + 14));
        g.DrawString(FitText(g, GetString(defect, "subcategoria"), f.Small, colW[2]), f.Small, new XSolidBrush(Slate), new XPoint(colX[2], rowY + 14));
        g.DrawString(sev.ToUpperInvariant(), f.Micro, new XSolidBrush(sevColor), new XPoint(colX[3], rowY + 14));
        g.DrawString(qty, f.Small, new XSolidBrush(Ink), new XPoint(colX[4] + 8, rowY + 14));
        g.DrawString(FitText(g, GetString(defect, "descripcion"), f.Small, colW[5]), f.Small, new XSolidBrush(Slate), new XPoint(colX[5], rowY + 14));
    }

    private static void DrawOfficialSeal(XGraphics g, PdfFonts f, double cx, double cy)
    {
        const double rOuter = 36d;
        const double rInner = 30d;
        g.DrawEllipse(new XPen(Navy, 1.1), cx - rOuter, cy - rOuter, rOuter * 2, rOuter * 2);
        g.DrawEllipse(new XPen(Navy, 0.5), cx - rInner, cy - rInner, rInner * 2, rInner * 2);
        g.DrawLine(new XPen(Navy, 0.5), cx - rInner + 2, cy - 8, cx + rInner - 2, cy - 8);
        g.DrawLine(new XPen(Navy, 0.5), cx - rInner + 2, cy + 8, cx + rInner - 2, cy + 8);
        g.DrawString("AUTOCHECK", f.Micro, new XSolidBrush(Navy), new XRect(cx - 28, cy - 22, 56, 12), XStringFormats.Center);
        g.DrawString("APROBADO", f.Small, new XSolidBrush(StampGreen), new XRect(cx - 28, cy - 7, 56, 14), XStringFormats.Center);
        g.DrawString("INTEC · ITV", f.Micro, new XSolidBrush(Navy), new XRect(cx - 28, cy + 9, 56, 12), XStringFormats.Center);
    }

    private static void DrawQrSquare(XGraphics g, double qrX, double qrY, double qrBox, string verifyUrl)
    {
        g.DrawRectangle(new XPen(RuleLight, 0.7), XBrushes.White, qrX, qrY, qrBox, qrBox);
        using var qr = QRCodeGenerator.GenerateQrCode(verifyUrl, QRCodeGenerator.ECCLevel.M);
        const double pad = 6d;
        var module = (qrBox - pad * 2) / qr.ModuleMatrix.Count;
        for (var row = 0; row < qr.ModuleMatrix.Count; row++)
        {
            for (var col = 0; col < qr.ModuleMatrix.Count; col++)
            {
                if (qr.ModuleMatrix[row][col])
                {
                    g.DrawRectangle(new XSolidBrush(Ink), qrX + pad + col * module, qrY + pad + row * module, module, module);
                }
            }
        }
    }

    private static void DrawCertificationBlock(XGraphics g, PdfPage page, PdfFonts f, double x, double y, double w, string verifyUrl, string manifestHash)
    {
        DrawSectionHeading(g, f, x, y, w, "05", "CERTIFICACION, FIRMA DIGITAL Y VERIFICACION PUBLICA");
        var by = y + 14;
        const double blockH = 122d;

        // Left: Seal + digital signature line
        var sigW = w * 0.30;
        DrawOfficialSeal(g, f, x + sigW / 2, by + 38);
        g.DrawLine(new XPen(RuleStrong, 0.6), x + 12, by + 88, x + sigW - 12, by + 88);
        g.DrawString("Emisor Academico AutoCheck", f.Small, new XSolidBrush(Ink), new XRect(x, by + 92, sigW, 12), XStringFormats.TopCenter);
        g.DrawString("Firma digital X.509 · SHA-256", f.Micro, new XSolidBrush(Muted), new XRect(x, by + 104, sigW, 12), XStringFormats.TopCenter);

        // Vertical hairline divider
        g.DrawLine(new XPen(RuleHair, 0.7), x + sigW + 6, by + 4, x + sigW + 6, by + blockH - 8);

        // Center: Verification text, URL and SHA-256 hash
        const double qrBox = 100d;
        var qrX = x + w - qrBox;
        var midX = x + sigW + 18;
        var midW = qrX - midX - 16;

        g.DrawString("VERIFICACION ELECTRONICA", f.Label, new XSolidBrush(Navy), new XPoint(midX, by + 14));
        var helperLines = WrapText(g, "Consulte la autenticidad de este certificado escaneando el codigo QR o abriendo el enlace publico de verificacion:", f.Small, midW, 3);
        for (var li = 0; li < helperLines.Count; li++)
        {
            g.DrawString(helperLines[li], f.Small, new XSolidBrush(Slate), new XPoint(midX, by + 26 + li * 10.5));
        }

        var urlY = by + 57;
        g.DrawLine(new XPen(RuleLight, 0.5), midX, urlY + 13, midX + midW, urlY + 13);
        g.DrawString(FitText(g, verifyUrl.Split('?')[0], f.Micro, midW), f.Micro, new XSolidBrush(Navy), new XPoint(midX, urlY + 9));
        page.AddWebLink(new PdfRectangle(g.Transformer.WorldToDefaultPage(new XRect(midX, urlY, midW, 15))), verifyUrl);

        g.DrawString("HUELLA SHA-256 DEL MANIFIESTO (manifiesto.json)", f.Label, new XSolidBrush(Muted), new XPoint(midX, by + 84));
        var half = manifestHash.Length / 2;
        g.DrawString(manifestHash[..half], f.Micro, new XSolidBrush(Ink), new XPoint(midX, by + 94));
        g.DrawString(manifestHash[half..], f.Micro, new XSolidBrush(Ink), new XPoint(midX, by + 102));
        g.DrawString("Archivos adjuntos verificables sin conexion: manifiesto.json / .sha256", f.Micro, new XSolidBrush(Muted), new XPoint(midX, by + 114));

        // Right: Crisp square QR (clickable in PDF viewers)
        DrawQrSquare(g, qrX, by + 6, qrBox, verifyUrl);
        page.AddWebLink(new PdfRectangle(g.Transformer.WorldToDefaultPage(new XRect(qrX, by + 6, qrBox, qrBox))), verifyUrl);
        g.DrawString("Escanear para verificar", f.Micro, new XSolidBrush(Muted), new XRect(qrX, by + 109, qrBox, 12), XStringFormats.TopCenter);
    }

    private static void DrawPage(PdfPage page, Certificate certificate, Inspection inspection, string verifyUrl)
    {
        using var vehicle = JsonDocument.Parse(inspection.VehicleSnapshot);
        using var center = JsonDocument.Parse(inspection.CenterSnapshot);
        using var defectsDoc = string.IsNullOrWhiteSpace(inspection.Defects)
            ? JsonDocument.Parse("[]")
            : JsonDocument.Parse(inspection.Defects);

        using var g = XGraphics.FromPdfPage(page);
        var f = PdfFonts.Create();
        var pageW = page.Width.Point;
        var pageH = page.Height.Point;
        const double margin = 42d;
        var contentW = pageW - margin * 2;

        g.DrawRectangle(XBrushes.White, 0, 0, pageW, pageH);
        // Subtle crisp outer print frame (hairline, formal certificate paper).
        g.DrawRectangle(new XPen(RuleLight, 0.7), 24, 24, pageW - 48, pageH - 48);

        DrawLetterhead(g, f, margin, 44, contentW, certificate, inspection);
        DrawTitleAndVerdict(g, f, margin, 130, contentW, inspection.Result ?? "Aprobado");
        DrawVehicleAndCenter(g, f, margin, 186, contentW, vehicle.RootElement, center.RootElement, inspection);
        DrawSummaryLedger(g, f, margin, 344, contentW, inspection);
        var afterDefectsY = DrawDefectsTable(g, f, margin, 412, contentW, defectsDoc.RootElement);
        DrawCertificationBlock(g, page, f, margin, Math.Max(afterDefectsY + 26, pageH - 210), contentW, verifyUrl, certificate.ManifestHash);

        var footY = pageH - 40;
        g.DrawLine(new XPen(RuleLight, 0.6), margin, footY - 12, margin + contentW, footY - 12);
        g.DrawString("Documento simulado exclusivamente para fines academicos (AutoCheck / INTEC). Sin validez legal ni oficial ante INTRANT.", f.Micro, new XSolidBrush(Muted), new XPoint(margin, footY));
        g.DrawString("Pagina 1 de 1", f.Micro, new XSolidBrush(Slate), new XRect(margin, footY - 8, contentW, 12), XStringFormats.TopRight);
    }

    public async Task<byte[]> Create(Certificate certificate, Inspection inspection, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var path = config["Certificates:PfxPath"];
        var password = config["Certificates:PfxPassword"];
        if (string.IsNullOrWhiteSpace(path))
        {
            throw ApiContract.Unavailable();
        }

        using var signingCertificate = X509CertificateLoader.LoadPkcs12FromFile(path, password, X509KeyStorageFlags.EphemeralKeySet);
        if (!signingCertificate.HasPrivateKey)
        {
            throw ApiContract.Unavailable();
        }

        var verifyUrl = CertificateQrUrl.Create(config, certificate);
        lock (FontLock)
        {
            GlobalFontSettings.FontResolver ??= new AcademicFontResolver();
        }

        using var pdf = new PdfDocument();
        pdf.Info.Title = "AutoCheck - Certificado de Inspeccion Tecnica Vehicular";
        pdf.Info.Author = "AutoCheck / INTEC";
        pdf.Info.Subject = $"Certificado {certificate.Id}";
        var page = pdf.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        DrawPage(page, certificate, inspection, verifyUrl);

        using var manifest = new MemoryStream(Encoding.UTF8.GetBytes(certificate.Manifest));
        pdf.AddEmbeddedFile("manifiesto.json", manifest);
        using var hash = new MemoryStream(Encoding.UTF8.GetBytes(certificate.ManifestHash));
        pdf.AddEmbeddedFile("manifiesto.sha256", hash);
        DigitalSignatureHandler.ForDocument(pdf, new PdfSharpDefaultSigner(signingCertificate, PdfMessageDigestType.SHA256), new DigitalSignatureOptions { Reason = "Emisor académico AutoCheck; integridad del PDF y manifiesto", Location = "República Dominicana" });
        using var output = new MemoryStream();
        await pdf.SaveAsync(output, false);
        ct.ThrowIfCancellationRequested();
        return output.ToArray();
    }
}

public sealed class CertificateIssuer(AutoCheckDb db, TimeProvider clock, IAcademicPdf pdf)
{
    // The caller owns the transaction and the inspection-scoped lock.
    public async Task<Certificate> Reserve(Guid inspectionId, CancellationToken ct)
    {
        var i = await db.Inspections.SingleOrDefaultAsync(x => x.Id == inspectionId, ct) ?? throw ApiContract.Missing();
        if (i.State != "CERRADA" || i.Result != "Aprobado")
        {
            throw ApiContract.Conflict(ApiErrorCode.InspeccionNoAprobada, "Solo una inspección aprobada puede generar certificado.");
        }

        var c = await db.Certificates.SingleOrDefaultAsync(x => x.InspectionId == inspectionId, ct);
        if (c is not null)
        {
            return c;
        }

        c = new()
        {
            InspectionId = i.Id,
            OwnerId = i.OwnerId,
            Issued = clock.GetUtcNow()
        };
        c.Manifest = CertificateManifest.Create(c, i);
        c.ManifestHash = ApiContract.Hash(c.Manifest);
        db.Certificates.Add(c);
        return c;
    }

    public async Task Complete(Guid inspectionId, CancellationToken ct)
    {
        var c = await Reserve(inspectionId, ct);
        if (c.State == "EMITIDO")
        {
            return;
        }

        var i = await db.Inspections.SingleAsync(x => x.Id == inspectionId, ct);
        var bytes = await pdf.Create(c, i, ct);
        c.Pdf = bytes;
        c.PdfHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        c.State = "EMITIDO";
    }
}
