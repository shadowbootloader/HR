using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace HR.Services.Org
{
    /// <summary>
    /// خروجی vsdx چارت مصوب. فایل بدون نصب Visio ساخته می‌شود و جریان مقصد باز می‌ماند.
    /// </summary>
    public sealed class VisioOrgChartExporter : IVisioOrgChartExporter
    {
        public const string EmptyChartsMessage = "فهرست چارت‌ها خالی است و خروجی Visio ساخته نمی‌شود.";
        public const string VacantLabel = "جایگاه خالی";
        public const string FontName = "Tahoma";

        private const string VisioNs = "http://schemas.microsoft.com/office/visio/2012/main";
        private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        private const string ContentTypeNs = "http://schemas.openxmlformats.org/package/2006/content-types";

        public VisioOrgChartExporter()
        {
        }

        public void Write(IReadOnlyList<OrgChartDocument> charts, Stream destination)
        {
            ArgumentNullException.ThrowIfNull(charts);
            ArgumentNullException.ThrowIfNull(destination);
            if (!destination.CanWrite)
                throw new ArgumentException("جریان مقصد قابل نوشتن نیست.", nameof(destination));
            if (charts.Count == 0)
                throw new InvalidOperationException(EmptyChartsMessage);

            var pages = new List<PreparedPage>(charts.Count);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < charts.Count; i++)
            {
                var chart = charts[i] ?? throw new ArgumentException("یکی از چارت‌ها خالی است.", nameof(charts));
                pages.Add(PreparePage(chart, i, usedNames));
            }

            using (var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true))
            {
                WriteEntry(zip, "[Content_Types].xml", ContentTypesXml(pages.Count));
                WriteEntry(zip, "_rels/.rels", PackageRelsXml());
                WriteEntry(zip, "docProps/app.xml", AppXml(pages));
                WriteEntry(zip, "docProps/core.xml", CoreXml());
                WriteEntry(zip, "docProps/custom.xml", CustomXml());
                WriteEntry(zip, "visio/document.xml", DocumentXml());
                WriteEntry(zip, "visio/_rels/document.xml.rels", DocumentRelsXml());
                WriteEntry(zip, "visio/windows.xml", WindowsXml());
                WriteEntry(zip, "visio/masters/masters.xml", MastersXml());
                WriteEntry(zip, "visio/masters/master1.xml", MasterContentsXml());
                WriteEntry(zip, "visio/masters/_rels/masters.xml.rels", MastersRelsXml());
                WriteEntry(zip, "visio/pages/pages.xml", PagesXml(pages));
                WriteEntry(zip, "visio/pages/_rels/pages.xml.rels", PagesRelsXml(pages.Count));
                for (var i = 0; i < pages.Count; i++)
                {
                    WriteEntry(zip, "visio/pages/page" + (i + 1) + ".xml", PageXml(pages[i]));
                    WriteEntry(zip, "visio/pages/_rels/page" + (i + 1) + ".xml.rels", PageRelsXml());
                }
            }
        }

        private static PreparedPage PreparePage(OrgChartDocument chart, int index, HashSet<string> usedNames)
        {
            var version = chart.Version ?? new OrgChartVersionInfo();
            var seats = chart.Seats ?? Array.Empty<OrgChartSeat>();
            var layout = ApprovedChartTreeLayout.Layout(seats);
            var pageName = UniquePageName(version.DepartmentTitle, index, usedNames);
            const double margin = 0.45;
            const double headingHeight = 1.35;
            const double headingGap = 0.28;
            var contentWidth = Math.Max(layout.Width, 6.4);
            var contentHeight = Math.Max(layout.Height, ApprovedChartTreeLayout.BoxHeight);
            var pageWidth = Math.Max(11.0, contentWidth + margin * 2);
            var pageHeight = Math.Max(8.5, headingHeight + headingGap + contentHeight + margin * 2);
            var originX = layout.Width <= 0
                ? (pageWidth - ApprovedChartTreeLayout.BoxWidth) / 2.0
                : (pageWidth - layout.Width) / 2.0;
            var chartTop = pageHeight - margin - headingHeight - headingGap;

            var shapes = new List<PreparedShape>();
            var nextId = 1;
            shapes.Add(PreparedShape.Heading(
                nextId++,
                pageWidth,
                pageHeight,
                margin,
                headingHeight,
                HeadingText(version, seats)));

            var idBySeat = new Dictionary<Guid, int>();
            foreach (var placed in layout.Seats)
            {
                var id = nextId++;
                idBySeat[placed.Seat.SeatId] = id;
                var pinX = originX + placed.X + placed.Width / 2.0;
                var pinY = chartTop - placed.Y - placed.Height / 2.0;
                shapes.Add(PreparedShape.SeatBox(id, placed, pinX, pinY));
            }

            var connects = new List<PreparedConnect>();
            foreach (var (parentId, childId) in layout.Edges)
            {
                if (!idBySeat.TryGetValue(parentId, out var parentShape) || !idBySeat.TryGetValue(childId, out var childShape))
                    continue;
                var parent = shapes.First(s => s.Id == parentShape);
                var child = shapes.First(s => s.Id == childShape);
                var beginX = parent.PinX;
                var beginY = parent.PinY - parent.Height / 2.0;
                var endX = child.PinX;
                var endY = child.PinY + child.Height / 2.0;
                var connectorId = nextId++;
                shapes.Add(PreparedShape.Connector(connectorId, parentShape, childShape, beginX, beginY, endX, endY));
                connects.Add(new PreparedConnect(connectorId, "BeginX", 9, parentShape, "Connections.X2", 102));
                connects.Add(new PreparedConnect(connectorId, "EndX", 12, childShape, "Connections.X1", 101));
            }

            return new PreparedPage(index, pageName, pageWidth, pageHeight, shapes, connects);
        }

        private static string HeadingText(OrgChartVersionInfo version, IReadOnlyList<OrgChartSeat> seats)
        {
            var department = SanitizeText(string.IsNullOrWhiteSpace(version.DepartmentTitle) ? "دپارتمان" : version.DepartmentTitle);
            var status = version.Status switch
            {
                OrgChartVersionStatus.Approved => "مصوب",
                OrgChartVersionStatus.Superseded => "جایگزین‌شده",
                _ => "پیش‌نویس"
            };
            var approvedAt = version.ApprovedAtUtc is DateTime at ? FormatPersianDate(at) : "—";
            var approver = string.IsNullOrWhiteSpace(version.ApprovedBy) ? "—" : SanitizeText(version.ApprovedBy);
            return string.Join("\n",
                "چارت سازمانی مصوب — " + department,
                "نسخه " + ToPersianDigits(version.VersionNumber.ToString(CultureInfo.InvariantCulture))
                    + "  ·  وضعیت: " + status,
                "تاریخ تصویب: " + approvedAt + "  ·  تصویب‌کننده: " + approver,
                "تعداد جایگاه: " + ToPersianDigits(seats.Count.ToString(CultureInfo.InvariantCulture))
                    + "  ·  جایگاه خالی: " + ToPersianDigits(seats.Count(s => s.IsVacant).ToString(CultureInfo.InvariantCulture)));
        }

        internal static string UniquePageName(string? departmentTitle, int index, HashSet<string> usedNames)
        {
            var raw = SanitizeText(departmentTitle ?? string.Empty).Trim();
            if (raw.Length == 0)
                raw = "دپارتمان";
            var cleaned = new StringBuilder(raw.Length);
            foreach (var ch in raw)
                cleaned.Append(IsInvalidPageChar(ch) ? ' ' : ch);

            var name = string.Join(" ", cleaned.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (name.Length == 0)
                name = "دپارتمان";
            if (name.Length > 50)
                name = name[..50].Trim();
            if (name.Length == 0)
                name = "دپارتمان";

            var candidate = name;
            var suffix = 2;
            while (!usedNames.Add(candidate))
            {
                var tail = " (" + suffix.ToString(CultureInfo.InvariantCulture) + ")";
                var budget = Math.Max(1, 50 - tail.Length);
                candidate = (name.Length > budget ? name[..budget].Trim() : name) + tail;
                suffix++;
                if (suffix > 1000)
                {
                    candidate = "صفحه " + (index + 1).ToString(CultureInfo.InvariantCulture);
                    usedNames.Add(candidate);
                    break;
                }
            }

            return candidate;
        }

        private static bool IsInvalidPageChar(char ch)
            => ch < 32 || ch is ':' or '\\' or '/' or '?' or '*' or '[' or ']' or '<' or '>' or '|' or '"';

        internal static string SanitizeText(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                var ch = value[i];
                if (char.IsHighSurrogate(ch))
                {
                    if (i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                    {
                        builder.Append(ch);
                        builder.Append(value[i + 1]);
                        i++;
                    }

                    continue;
                }

                if (char.IsLowSurrogate(ch))
                    continue;
                if (ch is '\t' or '\n' or '\r' || (ch >= 32 && ch != '\uFFFE' && ch != '\uFFFF'))
                    builder.Append(ch);
            }

            return builder.ToString();
        }

        private static string FormatPersianDate(DateTime value)
        {
            var calendar = new PersianCalendar();
            var utc = value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
            return ToPersianDigits($"{calendar.GetYear(utc):0000}/{calendar.GetMonth(utc):00}/{calendar.GetDayOfMonth(utc):00}");
        }

        private static string ToPersianDigits(string value)
        {
            var chars = value.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] is >= '0' and <= '9')
                    chars[i] = (char)('\u06F0' + (chars[i] - '0'));
            }

            return new string(chars);
        }

        private static void WriteEntry(ZipArchive zip, string name, string xml)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            writer.Write(xml);
        }

        private static string ContentTypesXml(int pageCount)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Types xmlns=\"" + ContentTypeNs + "\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.Append("<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>");
            sb.Append("<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>");
            sb.Append("<Override PartName=\"/docProps/custom.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.custom-properties+xml\"/>");
            sb.Append("<Override PartName=\"/visio/document.xml\" ContentType=\"application/vnd.ms-visio.drawing.main+xml\"/>");
            sb.Append("<Override PartName=\"/visio/windows.xml\" ContentType=\"application/vnd.ms-visio.windows+xml\"/>");
            sb.Append("<Override PartName=\"/visio/masters/masters.xml\" ContentType=\"application/vnd.ms-visio.masters+xml\"/>");
            sb.Append("<Override PartName=\"/visio/masters/master1.xml\" ContentType=\"application/vnd.ms-visio.master+xml\"/>");
            sb.Append("<Override PartName=\"/visio/pages/pages.xml\" ContentType=\"application/vnd.ms-visio.pages+xml\"/>");
            for (var i = 1; i <= pageCount; i++)
                sb.Append("<Override PartName=\"/visio/pages/page" + i + ".xml\" ContentType=\"application/vnd.ms-visio.page+xml\"/>");
            sb.Append("</Types>");
            return sb.ToString();
        }

        private static string PackageRelsXml() =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"" + PkgRelNs + "\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
            "<Relationship Id=\"rId2\" Type=\"http://schemas.microsoft.com/visio/2010/relationships/document\" Target=\"visio/document.xml\"/>" +
            "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/custom-properties\" Target=\"docProps/custom.xml\"/>" +
            "<Relationship Id=\"rId4\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties\" Target=\"docProps/app.xml\"/>" +
            "</Relationships>";

        private static string DocumentRelsXml() =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"" + PkgRelNs + "\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.microsoft.com/visio/2010/relationships/masters\" Target=\"masters/masters.xml\"/>" +
            "<Relationship Id=\"rId2\" Type=\"http://schemas.microsoft.com/visio/2010/relationships/pages\" Target=\"pages/pages.xml\"/>" +
            "<Relationship Id=\"rId3\" Type=\"http://schemas.microsoft.com/visio/2010/relationships/windows\" Target=\"windows.xml\"/>" +
            "</Relationships>";

        private static string MastersRelsXml() =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"" + PkgRelNs + "\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.microsoft.com/visio/2010/relationships/master\" Target=\"master1.xml\"/>" +
            "</Relationships>";

        private static string PagesRelsXml(int pageCount)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Relationships xmlns=\"" + PkgRelNs + "\">");
            for (var i = 1; i <= pageCount; i++)
                sb.Append("<Relationship Id=\"rId" + i + "\" Type=\"http://schemas.microsoft.com/visio/2010/relationships/page\" Target=\"page" + i + ".xml\"/>");
            sb.Append("</Relationships>");
            return sb.ToString();
        }

        private static string PageRelsXml() =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"" + PkgRelNs + "\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.microsoft.com/visio/2010/relationships/master\" Target=\"../masters/master1.xml\"/>" +
            "</Relationships>";

        private static string AppXml(List<PreparedPage> pages)
        {
            var titles = string.Concat(pages.Select(p => "<vt:lpstr>" + XmlEscape(p.Name) + "</vt:lpstr>"));
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\" xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\">" +
                "<Application>Microsoft Visio</Application><AppVersion>15.0000</AppVersion>" +
                "<HeadingPairs><vt:vector size=\"2\" baseType=\"variant\">" +
                "<vt:variant><vt:lpstr>Pages</vt:lpstr></vt:variant>" +
                "<vt:variant><vt:i4>" + pages.Count + "</vt:i4></vt:variant>" +
                "</vt:vector></HeadingPairs>" +
                "<TitlesOfParts><vt:vector size=\"" + pages.Count + "\" baseType=\"lpstr\">" + titles + "</vt:vector></TitlesOfParts>" +
                "<Company></Company></Properties>";
        }

        private static string CoreXml()
        {
            var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:dcmitype=\"http://purl.org/dc/dcmitype/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
                "<dc:title>چارت سازمانی مصوب</dc:title><dc:creator>HR</dc:creator><cp:lastModifiedBy>HR</cp:lastModifiedBy>" +
                "<dc:language>fa-IR</dc:language>" +
                "<dcterms:created xsi:type=\"dcterms:W3CDTF\">" + now + "</dcterms:created>" +
                "<dcterms:modified xsi:type=\"dcterms:W3CDTF\">" + now + "</dcterms:modified>" +
                "</cp:coreProperties>";
        }

        private static string CustomXml() =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/custom-properties\" xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\">" +
            "<property fmtid=\"{D5CDD505-2E9C-101B-9397-08002B2CF9AE}\" pid=\"2\" name=\"IsMetric\"><vt:bool>true</vt:bool></property>" +
            "<property fmtid=\"{D5CDD505-2E9C-101B-9397-08002B2CF9AE}\" pid=\"3\" name=\"BuildNumberEdited\"><vt:i4>1073743392</vt:i4></property>" +
            "</Properties>";

        private static string WindowsXml() =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Windows xmlns=\"" + VisioNs + "\" xmlns:r=\"" + RelNs + "\" ClientWidth=\"1920\" ClientHeight=\"1080\" xml:space=\"preserve\">" +
            "<Window ID=\"0\" WindowType=\"Drawing\" WindowState=\"1073741824\" Page=\"0\" ViewScale=\"1\" ViewCenterX=\"5.5\" ViewCenterY=\"4.25\"/></Windows>";

        private static string MastersXml() =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Masters xmlns=\"" + VisioNs + "\" xmlns:r=\"" + RelNs + "\" xml:space=\"preserve\">" +
            "<Master ID=\"4\" NameU=\"Dynamic connector\" Name=\"اتصال‌دهنده پویا\" Prompt=\"اتصال خط گزارش به جایگاه\" IconSize=\"1\" AlignName=\"2\" MatchByName=\"1\" IconUpdate=\"0\" UniqueID=\"{A1B2C3D4-0004-0000-8E40-00608CF305B2}\" BaseID=\"{F7290A45-E3AD-11D2-AE4F-006008C9F5A9}\" PatternFlags=\"0\" Hidden=\"0\">" +
            "<PageSheet LineStyle=\"0\" FillStyle=\"0\" TextStyle=\"0\">" +
            "<Cell N=\"PageWidth\" V=\"1\"/><Cell N=\"PageHeight\" V=\"1\"/>" +
            "<Cell N=\"PageScale\" V=\"1\" U=\"IN_F\"/><Cell N=\"DrawingScale\" V=\"1\" U=\"IN_F\"/>" +
            "</PageSheet><Rel r:id=\"rId1\"/></Master></Masters>";

        private static string MasterContentsXml() =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<MasterContents xmlns=\"" + VisioNs + "\" xmlns:r=\"" + RelNs + "\" xml:space=\"preserve\"><Shapes>" +
            "<Shape ID=\"5\" Type=\"Shape\" LineStyle=\"0\" FillStyle=\"0\" TextStyle=\"0\">" +
            "<Cell N=\"PinX\" V=\"0.5\" F=\"GUARD((BeginX+EndX)/2)\"/>" +
            "<Cell N=\"PinY\" V=\"0.5\" F=\"GUARD((BeginY+EndY)/2)\"/>" +
            "<Cell N=\"Width\" V=\"1\" F=\"GUARD(EndX-BeginX)\"/>" +
            "<Cell N=\"Height\" V=\"0\" F=\"GUARD(EndY-BeginY)\"/>" +
            "<Cell N=\"LocPinX\" V=\"0.5\" F=\"GUARD(Width*0.5)\"/>" +
            "<Cell N=\"LocPinY\" V=\"0\" F=\"GUARD(Height*0.5)\"/>" +
            "<Cell N=\"Angle\" V=\"0\" F=\"GUARD(0DA)\"/>" +
            "<Cell N=\"FlipX\" V=\"0\" F=\"GUARD(FALSE)\"/>" +
            "<Cell N=\"FlipY\" V=\"0\" F=\"GUARD(FALSE)\"/>" +
            "<Cell N=\"BeginX\" V=\"0\"/><Cell N=\"BeginY\" V=\"0.5\"/>" +
            "<Cell N=\"EndX\" V=\"1\"/><Cell N=\"EndY\" V=\"0.5\"/>" +
            "<Cell N=\"ObjType\" V=\"2\"/><Cell N=\"GlueType\" V=\"2\"/>" +
            "<Cell N=\"NoAlignBox\" V=\"1\"/><Cell N=\"DynFeedback\" V=\"0\"/>" +
            "<Cell N=\"FillPattern\" V=\"0\"/><Cell N=\"LinePattern\" V=\"1\"/>" +
            "<Section N=\"Geometry\" IX=\"0\"><Cell N=\"NoFill\" V=\"1\"/><Cell N=\"NoLine\" V=\"0\"/>" +
            "<Row T=\"MoveTo\" IX=\"1\"><Cell N=\"X\" V=\"0\" F=\"Width*0\"/><Cell N=\"Y\" V=\"0\" F=\"Height*0\"/></Row>" +
            "<Row T=\"LineTo\" IX=\"2\"><Cell N=\"X\" V=\"1\" F=\"Width*1\"/><Cell N=\"Y\" V=\"0\" F=\"Height*1\"/></Row>" +
            "</Section></Shape></Shapes></MasterContents>";

        private static string DocumentXml() =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<VisioDocument xmlns=\"" + VisioNs + "\" xmlns:r=\"" + RelNs + "\" xml:space=\"preserve\">" +
            "<DocumentSettings TopPage=\"0\" DefaultTextStyle=\"0\" DefaultLineStyle=\"0\" DefaultFillStyle=\"0\" DefaultGuideStyle=\"0\">" +
            "<GlueSettings>9</GlueSettings><SnapSettings>65847</SnapSettings><SnapExtensions>34</SnapExtensions>" +
            "<SnapAngles/><DynamicGridEnabled>1</DynamicGridEnabled>" +
            "<ProtectStyles>0</ProtectStyles><ProtectShapes>0</ProtectShapes><ProtectMasters>0</ProtectMasters><ProtectBkgnds>0</ProtectBkgnds>" +
            "</DocumentSettings>" +
            "<FaceNames>" +
            "<FaceName NameU=\"Tahoma\" UnicodeRanges=\"-1 -369098753 8 0\" CharSets=\"1073742335 -65536\" Flags=\"325\"/>" +
            "<FaceName NameU=\"Arial\" UnicodeRanges=\"-1 -369098753 8 0\" CharSets=\"1073742335 -65536\" Flags=\"325\"/>" +
            "<FaceName NameU=\"Segoe UI\" UnicodeRanges=\"-1 -369098753 8 0\" CharSets=\"1073742335 -65536\" Flags=\"325\"/>" +
            "</FaceNames>" +
            "<StyleSheets><StyleSheet ID=\"0\" NameU=\"No Style\" Name=\"No Style\">" +
            "<Cell N=\"EnableLineProps\" V=\"1\"/><Cell N=\"EnableFillProps\" V=\"1\"/><Cell N=\"EnableTextProps\" V=\"1\"/>" +
            "<Cell N=\"LineWeight\" V=\"0.01\"/><Cell N=\"LineColor\" V=\"#4B5563\"/><Cell N=\"LinePattern\" V=\"1\"/>" +
            "<Cell N=\"FillForegnd\" V=\"#FFFFFF\"/><Cell N=\"FillPattern\" V=\"1\"/>" +
            "<Cell N=\"VerticalAlign\" V=\"1\"/>" +
            "<Section N=\"Character\"><Row IX=\"0\">" +
            "<Cell N=\"Font\" V=\"Tahoma\"/><Cell N=\"ComplexScriptFont\" V=\"Tahoma\"/>" +
            "<Cell N=\"Color\" V=\"#1F2937\"/><Cell N=\"Size\" V=\"0.1388888888888889\"/>" +
            "<Cell N=\"LangID\" V=\"fa-IR\"/><Cell N=\"FontScale\" V=\"1\"/>" +
            "</Row></Section>" +
            "<Section N=\"Paragraph\"><Row IX=\"0\">" +
            "<Cell N=\"HorzAlign\" V=\"1\"/><Cell N=\"Flags\" V=\"1\"/><Cell N=\"SpLine\" V=\"-1.2\"/>" +
            "</Row></Section>" +
            "</StyleSheet></StyleSheets>" +
            "<DocumentSheet NameU=\"TheDoc\" Name=\"TheDoc\" LineStyle=\"0\" FillStyle=\"0\" TextStyle=\"0\">" +
            "<Cell N=\"DocLangID\" V=\"fa-IR\"/>" +
            "</DocumentSheet></VisioDocument>";

        private static string PagesXml(List<PreparedPage> pages)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Pages xmlns=\"" + VisioNs + "\" xmlns:r=\"" + RelNs + "\" xml:space=\"preserve\">");
            foreach (var page in pages)
            {
                sb.Append("<Page ID=\"" + page.Index + "\" NameU=\"" + XmlEscape(page.Name) + "\" Name=\"" + XmlEscape(page.Name) + "\" ViewScale=\"1\" ViewCenterX=\"" + F(page.Width / 2) + "\" ViewCenterY=\"" + F(page.Height / 2) + "\">");
                sb.Append("<PageSheet LineStyle=\"0\" FillStyle=\"0\" TextStyle=\"0\">");
                sb.Append("<Cell N=\"PageWidth\" V=\"" + F(page.Width) + "\"/>");
                sb.Append("<Cell N=\"PageHeight\" V=\"" + F(page.Height) + "\"/>");
                sb.Append("<Cell N=\"PageScale\" V=\"1\" U=\"IN_F\"/>");
                sb.Append("<Cell N=\"DrawingScale\" V=\"1\" U=\"IN_F\"/>");
                sb.Append("<Cell N=\"DrawingSizeType\" V=\"3\"/>");
                sb.Append("<Cell N=\"DrawingScaleType\" V=\"0\"/>");
                sb.Append("<Cell N=\"InhibitSnap\" V=\"0\"/>");
                sb.Append("<Cell N=\"PrintPageOrientation\" V=\"2\"/>");
                sb.Append("<Cell N=\"PaperKind\" V=\"9\"/>");
                sb.Append("<Section N=\"Layer\"><Row IX=\"0\">");
                sb.Append("<Cell N=\"Name\" V=\"چارت\"/><Cell N=\"Color\" V=\"255\"/><Cell N=\"Status\" V=\"0\"/>");
                sb.Append("<Cell N=\"Visible\" V=\"1\"/><Cell N=\"Print\" V=\"1\"/><Cell N=\"Active\" V=\"0\"/>");
                sb.Append("<Cell N=\"Lock\" V=\"0\"/><Cell N=\"Snap\" V=\"1\"/><Cell N=\"Glue\" V=\"1\"/>");
                sb.Append("<Cell N=\"NameUniv\" V=\"Chart\"/><Cell N=\"ColorTrans\" V=\"0\"/>");
                sb.Append("</Row></Section></PageSheet>");
                sb.Append("<Rel r:id=\"rId" + (page.Index + 1) + "\"/></Page>");
            }

            sb.Append("</Pages>");
            return sb.ToString();
        }

        private static string PageXml(PreparedPage page)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<PageContents xmlns=\"" + VisioNs + "\" xmlns:r=\"" + RelNs + "\" xml:space=\"preserve\"><Shapes>");
            foreach (var shape in page.Shapes)
                AppendShape(sb, shape);
            sb.Append("</Shapes>");
            if (page.Connects.Count > 0)
            {
                sb.Append("<Connects>");
                foreach (var connect in page.Connects)
                {
                    sb.Append("<Connect FromSheet=\"" + connect.FromSheet + "\" FromCell=\"" + connect.FromCell +
                              "\" FromPart=\"" + connect.FromPart + "\" ToSheet=\"" + connect.ToSheet +
                              "\" ToCell=\"" + connect.ToCell + "\" ToPart=\"" + connect.ToPart + "\"/>");
                }

                sb.Append("</Connects>");
            }

            sb.Append("</PageContents>");
            return sb.ToString();
        }

        private static void AppendShape(StringBuilder sb, PreparedShape shape)
        {
            if (shape.Kind == ShapeKind.Connector)
            {
                AppendConnector(sb, shape);
                return;
            }

            sb.Append("<Shape ID=\"" + shape.Id + "\" NameU=\"Shape." + shape.Id + "\" Name=\"" + XmlEscape(shape.DisplayName) +
                      "\" Type=\"Shape\" LineStyle=\"0\" FillStyle=\"0\" TextStyle=\"0\">");
            Cell(sb, "PinX", shape.PinX);
            Cell(sb, "PinY", shape.PinY);
            Cell(sb, "Width", shape.Width);
            Cell(sb, "Height", shape.Height);
            Cell(sb, "LocPinX", shape.Width / 2, "Width*0.5");
            Cell(sb, "LocPinY", shape.Height / 2, "Height*0.5");
            Cell(sb, "Angle", 0);
            Cell(sb, "FlipX", 0);
            Cell(sb, "FlipY", 0);
            Cell(sb, "FillForegnd", shape.Fill);
            Cell(sb, "FillPattern", 1);
            Cell(sb, "LineColor", shape.Line);
            Cell(sb, "LinePattern", shape.LinePattern);
            Cell(sb, "LineWeight", shape.LineWeight);
            Cell(sb, "VerticalAlign", 1);
            Cell(sb, "TextDirection", 1);
            Cell(sb, "LeftMargin", 0.06);
            Cell(sb, "RightMargin", 0.06);
            Cell(sb, "TopMargin", 0.04);
            Cell(sb, "BottomMargin", 0.04);
            Cell(sb, "TxtPinX", shape.Width / 2, "Width*0.5");
            Cell(sb, "TxtPinY", shape.Height / 2, "Height*0.5");
            Cell(sb, "TxtWidth", shape.Width, "Width*1");
            Cell(sb, "TxtHeight", shape.Height, "Height*1");
            Cell(sb, "TxtLocPinX", shape.Width / 2, "TxtWidth*0.5");
            Cell(sb, "TxtLocPinY", shape.Height / 2, "TxtHeight*0.5");
            Cell(sb, "TxtAngle", 0);

            if (shape.Kind == ShapeKind.Seat)
            {
                sb.Append("<Section N=\"Connection\">");
                sb.Append("<Row IX=\"0\"><Cell N=\"X\" V=\"" + F(shape.Width / 2) + "\" F=\"Width*0.5\"/><Cell N=\"Y\" V=\"" + F(shape.Height) + "\" F=\"Height*1\"/><Cell N=\"DirX\" V=\"0\"/><Cell N=\"DirY\" V=\"1\"/><Cell N=\"Type\" V=\"0\"/></Row>");
                sb.Append("<Row IX=\"1\"><Cell N=\"X\" V=\"" + F(shape.Width / 2) + "\" F=\"Width*0.5\"/><Cell N=\"Y\" V=\"0\" F=\"Height*0\"/><Cell N=\"DirX\" V=\"0\"/><Cell N=\"DirY\" V=\"-1\"/><Cell N=\"Type\" V=\"0\"/></Row>");
                sb.Append("</Section>");
                AppendSeatProperties(sb, shape);
            }

            AppendGeometryRect(sb);
            AppendText(sb, shape.Text, shape.Kind == ShapeKind.Heading);
            sb.Append("</Shape>");
        }

        private static void AppendConnector(StringBuilder sb, PreparedShape shape)
        {
            var width = shape.EndX - shape.BeginX;
            var height = shape.EndY - shape.BeginY;
            var pinX = (shape.BeginX + shape.EndX) / 2.0;
            var pinY = (shape.BeginY + shape.EndY) / 2.0;
            sb.Append("<Shape ID=\"" + shape.Id + "\" NameU=\"Dynamic connector." + shape.Id + "\" Name=\"Dynamic connector." +
                      shape.Id + "\" Type=\"Shape\" Master=\"4\" LineStyle=\"0\" FillStyle=\"0\" TextStyle=\"0\">");
            Cell(sb, "PinX", pinX, "GUARD((BeginX+EndX)/2)");
            Cell(sb, "PinY", pinY, "GUARD((BeginY+EndY)/2)");
            Cell(sb, "Width", width, "GUARD(EndX-BeginX)");
            Cell(sb, "Height", height, "GUARD(EndY-BeginY)");
            Cell(sb, "LocPinX", width / 2, "GUARD(Width*0.5)");
            Cell(sb, "LocPinY", height / 2, "GUARD(Height*0.5)");
            Cell(sb, "Angle", 0, "GUARD(0DA)");
            Cell(sb, "FlipX", 0, "GUARD(FALSE)");
            Cell(sb, "FlipY", 0, "GUARD(FALSE)");
            sb.Append("<Cell N=\"BeginX\" V=\"" + F(shape.BeginX) + "\" F=\"PAR(PNT(Sheet." + shape.ParentShapeId +
                      "!Connections.X2,Sheet." + shape.ParentShapeId + "!Connections.Y2))\"/>");
            sb.Append("<Cell N=\"BeginY\" V=\"" + F(shape.BeginY) + "\" F=\"PAR(PNT(Sheet." + shape.ParentShapeId +
                      "!Connections.X2,Sheet." + shape.ParentShapeId + "!Connections.Y2))\"/>");
            sb.Append("<Cell N=\"EndX\" V=\"" + F(shape.EndX) + "\" F=\"PAR(PNT(Sheet." + shape.ChildShapeId +
                      "!Connections.X1,Sheet." + shape.ChildShapeId + "!Connections.Y1))\"/>");
            sb.Append("<Cell N=\"EndY\" V=\"" + F(shape.EndY) + "\" F=\"PAR(PNT(Sheet." + shape.ChildShapeId +
                      "!Connections.X1,Sheet." + shape.ChildShapeId + "!Connections.Y1))\"/>");
            sb.Append("<Cell N=\"BegTrigger\" V=\"2\" F=\"_XFTRIGGER(Sheet." + shape.ParentShapeId + "!EventXFMod)\"/>");
            sb.Append("<Cell N=\"EndTrigger\" V=\"2\" F=\"_XFTRIGGER(Sheet." + shape.ChildShapeId + "!EventXFMod)\"/>");
            Cell(sb, "ObjType", 2);
            Cell(sb, "GlueType", 2);
            Cell(sb, "FillPattern", 0);
            Cell(sb, "LineColor", "#5B6B7C");
            Cell(sb, "LinePattern", 1);
            Cell(sb, "LineWeight", 0.012);
            Cell(sb, "BeginArrow", 0);
            Cell(sb, "EndArrow", 0);
            Cell(sb, "NoAlignBox", 1);
            sb.Append("<Section N=\"Geometry\" IX=\"0\"><Cell N=\"NoFill\" V=\"1\"/><Cell N=\"NoLine\" V=\"0\"/>");
            sb.Append("<Row T=\"MoveTo\" IX=\"1\"><Cell N=\"X\" V=\"0\" F=\"Width*0\"/><Cell N=\"Y\" V=\"0\" F=\"Height*0\"/></Row>");
            sb.Append("<Row T=\"LineTo\" IX=\"2\"><Cell N=\"X\" V=\"0\" F=\"Width*0\"/><Cell N=\"Y\" V=\"" + F(height / 2) + "\" F=\"Height*0.5\"/></Row>");
            sb.Append("<Row T=\"LineTo\" IX=\"3\"><Cell N=\"X\" V=\"" + F(width) + "\" F=\"Width*1\"/><Cell N=\"Y\" V=\"" + F(height / 2) + "\" F=\"Height*0.5\"/></Row>");
            sb.Append("<Row T=\"LineTo\" IX=\"4\"><Cell N=\"X\" V=\"" + F(width) + "\" F=\"Width*1\"/><Cell N=\"Y\" V=\"" + F(height) + "\" F=\"Height*1\"/></Row>");
            sb.Append("</Section></Shape>");
        }

        private static void AppendGeometryRect(StringBuilder sb)
        {
            sb.Append("<Section N=\"Geometry\" IX=\"0\"><Cell N=\"NoFill\" V=\"0\"/><Cell N=\"NoLine\" V=\"0\"/>");
            sb.Append("<Row T=\"RelMoveTo\" IX=\"1\"><Cell N=\"X\" V=\"0\"/><Cell N=\"Y\" V=\"0\"/></Row>");
            sb.Append("<Row T=\"RelLineTo\" IX=\"2\"><Cell N=\"X\" V=\"1\"/><Cell N=\"Y\" V=\"0\"/></Row>");
            sb.Append("<Row T=\"RelLineTo\" IX=\"3\"><Cell N=\"X\" V=\"1\"/><Cell N=\"Y\" V=\"1\"/></Row>");
            sb.Append("<Row T=\"RelLineTo\" IX=\"4\"><Cell N=\"X\" V=\"0\"/><Cell N=\"Y\" V=\"1\"/></Row>");
            sb.Append("<Row T=\"RelLineTo\" IX=\"5\"><Cell N=\"X\" V=\"0\"/><Cell N=\"Y\" V=\"0\"/></Row>");
            sb.Append("</Section>");
        }

        private static void AppendSeatProperties(StringBuilder sb, PreparedShape shape)
        {
            sb.Append("<Section N=\"Property\">");
            AppendPropertyRow(sb, "SeatId", "SeatId", shape.SeatId, 0);
            AppendPropertyRow(sb, "ParentSeatId", "ParentSeatId", shape.ParentSeatId, 0);
            AppendPropertyRow(sb, "IsVacant", "IsVacant", shape.IsVacant ? "1" : "0", 3);
            sb.Append("</Section>");
        }

        private static void AppendPropertyRow(StringBuilder sb, string name, string label, string value, int type)
        {
            sb.Append("<Row N=\"" + name + "\">");
            sb.Append("<Cell N=\"Label\" V=\"" + XmlEscape(label) + "\"/>");
            sb.Append("<Cell N=\"Value\" V=\"" + XmlEscape(value) + "\" U=\"STR\"/>");
            sb.Append("<Cell N=\"Type\" V=\"" + type.ToString(CultureInfo.InvariantCulture) + "\"/>");
            sb.Append("<Cell N=\"Invisible\" V=\"0\"/>");
            sb.Append("</Row>");
        }

        private static void AppendText(StringBuilder sb, string text, bool heading)
        {
            var size = heading ? 0.16 : 0.125;
            sb.Append("<Section N=\"Character\"><Row IX=\"0\">");
            sb.Append("<Cell N=\"Font\" V=\"Tahoma\"/>");
            sb.Append("<Cell N=\"ComplexScriptFont\" V=\"Tahoma\"/>");
            sb.Append("<Cell N=\"Color\" V=\"#1F2937\"/>");
            sb.Append("<Cell N=\"Style\" V=\"" + (heading ? "1" : "0") + "\"/>");
            sb.Append("<Cell N=\"Size\" V=\"" + F(size) + "\" U=\"IN\"/>");
            sb.Append("<Cell N=\"LangID\" V=\"fa-IR\"/>");
            sb.Append("<Cell N=\"FontScale\" V=\"1\"/>");
            sb.Append("</Row></Section>");
            sb.Append("<Section N=\"Paragraph\"><Row IX=\"0\">");
            sb.Append("<Cell N=\"HorzAlign\" V=\"" + (heading ? "2" : "1") + "\"/>");
            sb.Append("<Cell N=\"Flags\" V=\"1\"/>");
            sb.Append("<Cell N=\"SpLine\" V=\"-1.15\"/>");
            sb.Append("</Row></Section>");
            sb.Append("<Text><cp IX=\"0\"/><pp IX=\"0\"/>" + XmlEscape(RtlText(text)) + "</Text>");
        }

        private static void Cell(StringBuilder sb, string name, double value, string? formula = null)
        {
            sb.Append("<Cell N=\"" + name + "\" V=\"" + F(value) + "\"");
            if (formula != null)
                sb.Append(" F=\"" + XmlEscape(formula) + "\"");
            sb.Append("/>");
        }

        private static void Cell(StringBuilder sb, string name, string value)
            => sb.Append("<Cell N=\"" + name + "\" V=\"" + XmlEscape(value) + "\"/>");

        private static void Cell(StringBuilder sb, string name, int value)
            => sb.Append("<Cell N=\"" + name + "\" V=\"" + value.ToString(CultureInfo.InvariantCulture) + "\"/>");

        private static string F(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                value = 0;
            return value.ToString("0.############", CultureInfo.InvariantCulture);
        }

        private static string RtlText(string text)
        {
            var lines = SanitizeText(text).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            return string.Join("\n", lines.Select(line => "\u200F" + line));
        }

        private static string XmlEscape(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            return SanitizeText(value)
                .Replace("&", "&amp;", StringComparison.Ordinal)
                .Replace("<", "&lt;", StringComparison.Ordinal)
                .Replace(">", "&gt;", StringComparison.Ordinal)
                .Replace("\"", "&quot;", StringComparison.Ordinal)
                .Replace("'", "&apos;", StringComparison.Ordinal);
        }

        private enum ShapeKind { Heading, Seat, Connector }

        private sealed class PreparedPage
        {
            public PreparedPage(int index, string name, double width, double height, List<PreparedShape> shapes, List<PreparedConnect> connects)
            {
                Index = index;
                Name = name;
                Width = width;
                Height = height;
                Shapes = shapes;
                Connects = connects;
            }

            public int Index { get; }
            public string Name { get; }
            public double Width { get; }
            public double Height { get; }
            public List<PreparedShape> Shapes { get; }
            public List<PreparedConnect> Connects { get; }
        }

        private sealed class PreparedShape
        {
            public int Id { get; init; }
            public ShapeKind Kind { get; init; }
            public string DisplayName { get; init; } = string.Empty;
            public double PinX { get; init; }
            public double PinY { get; init; }
            public double Width { get; init; }
            public double Height { get; init; }
            public string Fill { get; init; } = "#FFFFFF";
            public string Line { get; init; } = "#4B5563";
            public int LinePattern { get; init; } = 1;
            public double LineWeight { get; init; } = 0.012;
            public string Text { get; init; } = string.Empty;
            public string SeatId { get; init; } = string.Empty;
            public string ParentSeatId { get; init; } = string.Empty;
            public bool IsVacant { get; init; }
            public int ParentShapeId { get; init; }
            public int ChildShapeId { get; init; }
            public double BeginX { get; init; }
            public double BeginY { get; init; }
            public double EndX { get; init; }
            public double EndY { get; init; }

            public static PreparedShape Heading(int id, double pageWidth, double pageHeight, double margin, double headingHeight, string text)
                => new()
                {
                    Id = id,
                    Kind = ShapeKind.Heading,
                    DisplayName = "Heading",
                    PinX = pageWidth / 2.0,
                    PinY = pageHeight - margin - headingHeight / 2.0,
                    Width = pageWidth - margin * 2,
                    Height = headingHeight,
                    Fill = "#F8FAFC",
                    Line = "#CBD5E1",
                    LinePattern = 1,
                    LineWeight = 0.01,
                    Text = text
                };

            public static PreparedShape SeatBox(int id, PlacedSeat placed, double pinX, double pinY)
            {
                var seat = placed.Seat;
                var vacant = seat.IsVacant;
                var title = SanitizeText(string.IsNullOrWhiteSpace(seat.Title) ? "بدون عنوان" : seat.Title);
                var occupant = vacant
                    ? VacantLabel
                    : SanitizeText(string.IsNullOrWhiteSpace(seat.OccupantName) ? "—" : seat.OccupantName);
                var profile = SanitizeText(string.IsNullOrWhiteSpace(seat.JobProfileTitle) ? "—" : seat.JobProfileTitle);
                var text = title + "\n" + occupant + "\n" + profile;
                return new PreparedShape
                {
                    Id = id,
                    Kind = ShapeKind.Seat,
                    DisplayName = title,
                    PinX = pinX,
                    PinY = pinY,
                    Width = placed.Width,
                    Height = placed.Height,
                    Fill = vacant ? "#F3F4F6" : "#F4F7FB",
                    Line = vacant ? "#6B7280" : "#3D5A73",
                    LinePattern = vacant ? 2 : 1,
                    LineWeight = vacant ? 0.016 : 0.012,
                    Text = text,
                    SeatId = seat.SeatId.ToString("D"),
                    ParentSeatId = seat.ReportsToSeatId is Guid parent ? parent.ToString("D") : string.Empty,
                    IsVacant = vacant
                };
            }

            public static PreparedShape Connector(int id, int parentShapeId, int childShapeId, double beginX, double beginY, double endX, double endY)
                => new()
                {
                    Id = id,
                    Kind = ShapeKind.Connector,
                    DisplayName = "Connector",
                    ParentShapeId = parentShapeId,
                    ChildShapeId = childShapeId,
                    BeginX = beginX,
                    BeginY = beginY,
                    EndX = endX,
                    EndY = endY
                };
        }

        private readonly record struct PreparedConnect(
            int FromSheet,
            string FromCell,
            int FromPart,
            int ToSheet,
            string ToCell,
            int ToPart);
    }
}
