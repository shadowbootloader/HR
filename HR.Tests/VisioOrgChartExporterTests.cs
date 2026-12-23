using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using HR.Services.Org;

namespace HR.Tests;

public class VisioOrgChartExporterTests
{
    private static readonly XNamespace Visio = "http://schemas.microsoft.com/office/visio/2012/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";

    [Fact]
    public void EmptyChartList_ThrowsPersianException_AndLeavesStreamOpen()
    {
        using var stream = new MemoryStream();
        var exporter = new VisioOrgChartExporter();

        var error = Assert.Throws<InvalidOperationException>(() => exporter.Write(Array.Empty<OrgChartDocument>(), stream));

        Assert.Equal(VisioOrgChartExporter.EmptyChartsMessage, error.Message);
        Assert.Contains("خالی", error.Message);
        Assert.True(stream.CanWrite);
        stream.WriteByte(1);
    }

    [Fact]
    public void Package_HasRequiredPartsRelationshipsAndContentTypes()
    {
        using var package = Export(SampleChart("مالی", seats: OneSeat()));
        Assert.Equal("application/vnd.ms-visio.drawing.main+xml", ContentType(package, "/visio/document.xml"));
        Assert.Equal("application/vnd.ms-visio.pages+xml", ContentType(package, "/visio/pages/pages.xml"));
        Assert.Equal("application/vnd.ms-visio.page+xml", ContentType(package, "/visio/pages/page1.xml"));
        Assert.Equal("application/vnd.ms-visio.windows+xml", ContentType(package, "/visio/windows.xml"));
        Assert.Equal("application/vnd.ms-visio.masters+xml", ContentType(package, "/visio/masters/masters.xml"));
        Assert.Equal("application/vnd.ms-visio.master+xml", ContentType(package, "/visio/masters/master1.xml"));

        var rootRels = Load(package, "_rels/.rels");
        Assert.Contains(rootRels.Root!.Elements(PkgRel + "Relationship"),
            r => (string?)r.Attribute("Type") == "http://schemas.microsoft.com/visio/2010/relationships/document"
                 && (string?)r.Attribute("Target") == "visio/document.xml");

        var docRels = Load(package, "visio/_rels/document.xml.rels");
        Assert.Contains(docRels.Root!.Elements(PkgRel + "Relationship"),
            r => (string?)r.Attribute("Type") == "http://schemas.microsoft.com/visio/2010/relationships/pages");
        Assert.Contains(docRels.Root!.Elements(PkgRel + "Relationship"),
            r => (string?)r.Attribute("Type") == "http://schemas.microsoft.com/visio/2010/relationships/windows");
        Assert.Contains(docRels.Root!.Elements(PkgRel + "Relationship"),
            r => (string?)r.Attribute("Type") == "http://schemas.microsoft.com/visio/2010/relationships/masters");

        var pagesRels = Load(package, "visio/pages/_rels/pages.xml.rels");
        Assert.Contains(pagesRels.Root!.Elements(PkgRel + "Relationship"),
            r => (string?)r.Attribute("Target") == "page1.xml"
                 && (string?)r.Attribute("Type") == "http://schemas.microsoft.com/visio/2010/relationships/page");

        var document = Load(package, "visio/document.xml");
        Assert.Equal(Visio + "VisioDocument", document.Root!.Name);
        Assert.Equal("fa-IR", document.Descendants(Visio + "Cell").First(c => (string?)c.Attribute("N") == "DocLangID").Attribute("V")!.Value);
        Assert.Contains(document.Descendants(Visio + "FaceName"), f => (string?)f.Attribute("NameU") == "Tahoma");

        var windows = Load(package, "visio/windows.xml");
        Assert.Equal(Visio + "Windows", windows.Root!.Name);

        foreach (var part in new[] { "[Content_Types].xml", "visio/document.xml", "visio/pages/pages.xml", "visio/pages/page1.xml", "visio/windows.xml" })
            AssertWellFormed(package, part);
    }

    [Fact]
    public void OneSeatChart_WritesHeadingPersianTextAndSeatShape()
    {
        var seatId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var chart = SampleChart(
            "فناوری اطلاعات",
            version: 3,
            status: OrgChartVersionStatus.Approved,
            approvedBy: "سارا محمدی",
            approvedAt: new DateTime(2026, 3, 21, 0, 0, 0, DateTimeKind.Utc),
            seats: new[]
            {
                Seat(seatId, "مدیر فناوری", occupant: "نیما رضایی", profile: "مدیر واحد")
            });

        using var package = Export(chart);
        var pages = Load(package, "visio/pages/pages.xml");
        var page = Assert.Single(pages.Root!.Elements(Visio + "Page"));
        Assert.Equal("فناوری اطلاعات", (string?)page.Attribute("Name"));
        Assert.Equal("فناوری اطلاعات", (string?)page.Attribute("NameU"));

        var xml = Read(package, "visio/pages/page1.xml");
        Assert.Contains("چارت سازمانی مصوب", xml);
        Assert.Contains("فناوری اطلاعات", xml);
        Assert.Contains("مصوب", xml);
        Assert.Contains("سارا محمدی", xml);
        Assert.Contains("مدیر فناوری", xml);
        Assert.Contains("نیما رضایی", xml);
        Assert.Contains("مدیر واحد", xml);
        Assert.Contains("Tahoma", xml);
        Assert.Contains("Flags\" V=\"1\"", xml);
        Assert.Contains("TextDirection\" V=\"1\"", xml);
        Assert.Contains("\u200F", xml);

        var pageXml = Load(package, "visio/pages/page1.xml");
        var seat = SeatShapes(pageXml).Single();
        Assert.Equal(seatId.ToString("D"), Property(seat, "SeatId"));
        Assert.Equal("", Property(seat, "ParentSeatId"));
        Assert.Equal("0", Property(seat, "IsVacant"));
        Assert.Empty(pageXml.Descendants(Visio + "Connect"));
        AssertFitsPage(pages, pageXml);
    }

    [Fact]
    public void VacantSeat_UsesLabelAndDashedLine_NotColourAlone()
    {
        var manager = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var vacant = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var chart = SampleChart("مالی", seats: new[]
        {
            Seat(manager, "مدیر مالی", occupant: "لیلا احمدی", profile: "مدیر"),
            Seat(vacant, "کارشناس بودجه", occupant: null, profile: "کارشناس", reportsTo: manager)
        });

        using var package = Export(chart);
        var pageXml = Load(package, "visio/pages/page1.xml");
        var vacantShape = SeatShapes(pageXml).Single(s => Property(s, "SeatId") == vacant.ToString("D"));
        var text = string.Concat(vacantShape.Descendants(Visio + "Text").Select(t => t.Value));
        Assert.Contains(VisioOrgChartExporter.VacantLabel, text);
        Assert.Equal("1", Property(vacantShape, "IsVacant"));
        Assert.Equal(manager.ToString("D"), Property(vacantShape, "ParentSeatId"));
        Assert.Equal("2", Cell(vacantShape, "LinePattern"));
        var occupied = SeatShapes(pageXml).Single(s => Property(s, "SeatId") == manager.ToString("D"));
        Assert.Equal("1", Cell(occupied, "LinePattern"));
        Assert.DoesNotContain(VisioOrgChartExporter.VacantLabel, string.Concat(occupied.Descendants(Visio + "Text").Select(t => t.Value)));
    }

    [Fact]
    public void ReportingLines_AreGluedConnectors()
    {
        var root = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1");
        var child = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa2");
        using var package = Export(SampleChart("عملیات", seats: new[]
        {
            Seat(root, "مدیر عملیات", occupant: "کاوه نوری", profile: "مدیر"),
            Seat(child, "سرپرست شیفت", occupant: "مینا کاظمی", profile: "سرپرست", reportsTo: root)
        }));

        var pageXml = Load(package, "visio/pages/page1.xml");
        var connects = pageXml.Descendants(Visio + "Connect").ToList();
        Assert.Equal(2, connects.Count);
        var connectorId = (string?)connects[0].Attribute("FromSheet");
        Assert.All(connects, c => Assert.Equal(connectorId, (string?)c.Attribute("FromSheet")));
        Assert.Contains(connects, c => (string?)c.Attribute("FromCell") == "BeginX");
        Assert.Contains(connects, c => (string?)c.Attribute("FromCell") == "EndX");

        var connector = pageXml.Descendants(Visio + "Shape").Single(s => (string?)s.Attribute("ID") == connectorId);
        Assert.Equal("4", (string?)connector.Attribute("Master"));
        Assert.Contains("PAR(PNT(Sheet.", CellFormula(connector, "BeginX"));
        Assert.Contains("Connections.X2", CellFormula(connector, "BeginX"));
        Assert.Contains("Connections.X1", CellFormula(connector, "EndX"));
        Assert.Equal("2", Cell(connector, "ObjType"));

        var pageRels = Load(package, "visio/pages/_rels/page1.xml.rels");
        Assert.Contains(pageRels.Root!.Elements(PkgRel + "Relationship"),
            r => (string?)r.Attribute("Target") == "../masters/master1.xml");
    }

    [Fact]
    public void Layout_DoesNotOverlap_ForDeepWideForestAndHundredSeats()
    {
        AssertNoOverlap(SampleChart("تک‌نفره", seats: OneSeat()));
        AssertNoOverlap(SampleChart("عریض", seats: WideChart(12)));
        AssertNoOverlap(SampleChart("عمیق", seats: DeepChart(10)));
        AssertNoOverlap(SampleChart("جنگل", seats: ForestChart()));
        AssertNoOverlap(SampleChart("صد جایگاه", seats: HundredSeatChart()));
        AssertNoOverlap(SampleChart("پانزده", seats: FifteenSeatChart()));
    }

    [Fact]
    public void Page_FitsWholeChart()
    {
        using var package = Export(SampleChart("گسترده", seats: HundredSeatChart()));
        var pages = Load(package, "visio/pages/pages.xml");
        var pageXml = Load(package, "visio/pages/page1.xml");
        AssertFitsPage(pages, pageXml);
        Assert.True(SeatShapes(pageXml).Count() == 100);
    }

    [Fact]
    public void MissingParentAndCycle_DoNotHangOrCrash()
    {
        var a = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
        var b = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
        var c = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003");
        var missing = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000099");
        var chart = SampleChart("حلقه", seats: new[]
        {
            Seat(a, "الف", occupant: "نفر الف", profile: "نقش", reportsTo: b),
            Seat(b, "ب", occupant: "نفر ب", profile: "نقش", reportsTo: a),
            Seat(c, "ج", occupant: null, profile: "نقش", reportsTo: missing)
        });

        using var package = Export(chart);
        var pageXml = Load(package, "visio/pages/page1.xml");
        Assert.Equal(3, SeatShapes(pageXml).Count());
        AssertNoOverlap(chart);
    }

    [Fact]
    public void UserText_EscapesXmlAndDropsInvalidCharacters()
    {
        var seatId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var dirty = "عنوان <الف> و \"ب\" & ج\u0001پایان";
        var chart = SampleChart("دپارتمان <ویژه> & تست", seats: new[]
        {
            Seat(seatId, dirty, occupant: "نام\u0002شخص", profile: "پروفایل > یک")
        });

        using var package = Export(chart);
        var xml = Read(package, "visio/pages/page1.xml");
        AssertWellFormed(package, "visio/pages/page1.xml");
        Assert.Equal(-1, xml.IndexOf('\u0001'));
        Assert.Equal(-1, xml.IndexOf('\u0002'));
        Assert.Contains("&lt;الف&gt;", xml);
        Assert.Contains("&amp;", xml);
        Assert.Contains("پروفایل &gt; یک", xml);

        var pages = Load(package, "visio/pages/pages.xml");
        var name = (string?)pages.Root!.Elements(Visio + "Page").Single().Attribute("Name");
        Assert.DoesNotContain("<", name);
        Assert.DoesNotContain(">", name);
        Assert.Contains("دپارتمان", name);
        Assert.Contains("ویژه", name);
    }

    [Fact]
    public void DuplicateAndInvalidDepartmentNames_BecomeValidUniquePages()
    {
        var charts = new[]
        {
            SampleChart("مالی/ستاد:۱", seats: OneSeat()),
            SampleChart("مالی/ستاد:۱", seats: OneSeat("22222222-2222-2222-2222-222222222222")),
            SampleChart("   ", seats: OneSeat("33333333-3333-3333-3333-333333333333"))
        };

        using var package = Export(charts);
        var pages = Load(package, "visio/pages/pages.xml").Root!.Elements(Visio + "Page").ToList();
        Assert.Equal(3, pages.Count);
        var names = pages.Select(p => (string)p.Attribute("Name")!).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(names, name =>
        {
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.DoesNotContain("/", name);
            Assert.DoesNotContain(":", name);
        });
        Assert.Contains(package.Entries, e => e.FullName == "visio/pages/page3.xml");
        Assert.Equal("application/vnd.ms-visio.page+xml", ContentType(package, "/visio/pages/page2.xml"));
    }

    [Fact]
    public void DestinationStream_StaysOpen_AndMayBeNonSeekable()
    {
        using var inner = new MemoryStream();
        using var stream = new NonSeekableWriteStream(inner);
        new VisioOrgChartExporter().Write(new[] { SampleChart("حقوقی", seats: OneSeat()) }, stream);
        Assert.True(stream.CanWrite);
        Assert.True(inner.Length > 0);
        inner.Position = 0;
        using var zip = new ZipArchive(inner, ZipArchiveMode.Read, leaveOpen: true);
        Assert.NotNull(zip.GetEntry("visio/pages/page1.xml"));
        inner.WriteByte(0);
    }

    [Fact]
    public void DraftChart_HeadingShowsDraftStatus()
    {
        using var package = Export(SampleChart("منابع انسانی", status: OrgChartVersionStatus.Draft, seats: OneSeat()));
        var xml = Read(package, "visio/pages/page1.xml");
        Assert.Contains("پیش‌نویس", xml);
        Assert.Contains("تاریخ تصویب: —", xml);
    }

    private static void AssertNoOverlap(OrgChartDocument chart)
    {
        using var package = Export(chart);
        var pageXml = Load(package, "visio/pages/page1.xml");
        var boxes = SeatShapes(pageXml).Select(Bounds).ToList();
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.False(Overlaps(boxes[i], boxes[j]), $"seat boxes {i} and {j} overlap");
        }
    }

    private static void AssertFitsPage(XDocument pages, XDocument pageXml)
    {
        var page = pages.Root!.Elements(Visio + "Page").First();
        var width = double.Parse(Cell(page.Element(Visio + "PageSheet")!, "PageWidth"), CultureInfo.InvariantCulture);
        var height = double.Parse(Cell(page.Element(Visio + "PageSheet")!, "PageHeight"), CultureInfo.InvariantCulture);
        foreach (var shape in pageXml.Descendants(Visio + "Shape").Where(s => s.Element(Visio + "Section") != null || CellOrNull(s, "PinX") != null))
        {
            if (CellOrNull(shape, "BeginX") != null)
                continue;
            var box = Bounds(shape);
            Assert.True(box.Left >= -0.01, "shape left of page");
            Assert.True(box.Bottom >= -0.01, "shape below page");
            Assert.True(box.Right <= width + 0.01, "shape right of page");
            Assert.True(box.Top <= height + 0.01, "shape above page");
        }
    }

    private static (double Left, double Right, double Bottom, double Top) Bounds(XElement shape)
    {
        var pinX = double.Parse(Cell(shape, "PinX"), CultureInfo.InvariantCulture);
        var pinY = double.Parse(Cell(shape, "PinY"), CultureInfo.InvariantCulture);
        var width = double.Parse(Cell(shape, "Width"), CultureInfo.InvariantCulture);
        var height = double.Parse(Cell(shape, "Height"), CultureInfo.InvariantCulture);
        return (pinX - width / 2, pinX + width / 2, pinY - height / 2, pinY + height / 2);
    }

    private static bool Overlaps(
        (double Left, double Right, double Bottom, double Top) a,
        (double Left, double Right, double Bottom, double Top) b)
        => a.Left < b.Right - 0.001 && a.Right > b.Left + 0.001 && a.Bottom < b.Top - 0.001 && a.Top > b.Bottom + 0.001;

    private static IEnumerable<XElement> SeatShapes(XDocument pageXml)
        => pageXml.Descendants(Visio + "Shape").Where(s => PropertyOrNull(s, "SeatId") != null);

    private static string Property(XElement shape, string name)
        => PropertyOrNull(shape, name) ?? throw new InvalidOperationException(name);

    private static string? PropertyOrNull(XElement shape, string name)
        => shape.Elements(Visio + "Section")
            .Where(s => (string?)s.Attribute("N") == "Property")
            .SelectMany(s => s.Elements(Visio + "Row"))
            .Where(r => (string?)r.Attribute("N") == name)
            .Select(r => (string?)r.Elements(Visio + "Cell").First(c => (string?)c.Attribute("N") == "Value").Attribute("V"))
            .FirstOrDefault();

    private static string Cell(XElement parent, string name)
        => CellOrNull(parent, name) ?? throw new InvalidOperationException(name);

    private static string? CellOrNull(XElement parent, string name)
        => parent.Elements(Visio + "Cell").FirstOrDefault(c => (string?)c.Attribute("N") == name)?.Attribute("V")?.Value;

    private static string CellFormula(XElement parent, string name)
        => parent.Elements(Visio + "Cell").First(c => (string?)c.Attribute("N") == name).Attribute("F")?.Value ?? "";

    private static ZipArchive Export(params OrgChartDocument[] charts)
        => Export((IReadOnlyList<OrgChartDocument>)charts);

    private static ZipArchive Export(OrgChartDocument chart)
        => Export(new[] { chart });

    private static ZipArchive Export(IReadOnlyList<OrgChartDocument> charts)
    {
        var stream = new MemoryStream();
        new VisioOrgChartExporter().Write(charts, stream);
        stream.Position = 0;
        return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
    }

    private static string ContentType(ZipArchive package, string partName)
    {
        var xml = Load(package, "[Content_Types].xml");
        return xml.Root!.Elements(Ct + "Override")
            .Single(e => (string?)e.Attribute("PartName") == partName)
            .Attribute("ContentType")!.Value;
    }

    private static XDocument Load(ZipArchive package, string name)
    {
        using var stream = package.GetEntry(name)!.Open();
        return XDocument.Load(stream);
    }

    private static string Read(ZipArchive package, string name)
    {
        using var stream = package.GetEntry(name)!.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static void AssertWellFormed(ZipArchive package, string name)
    {
        var xml = Read(package, name);
        var _ = XDocument.Parse(xml);
        Assert.DoesNotContain('\u0000', xml);
    }

    private static OrgChartDocument SampleChart(
        string department,
        int version = 1,
        OrgChartVersionStatus status = OrgChartVersionStatus.Approved,
        string? approvedBy = "زهرا کریمی",
        DateTime? approvedAt = null,
        IReadOnlyList<OrgChartSeat>? seats = null)
        => new()
        {
            Version = new OrgChartVersionInfo
            {
                VersionId = Guid.NewGuid(),
                DepartmentId = 2,
                DepartmentTitle = department,
                VersionNumber = version,
                Status = status,
                CreatedAtUtc = DateTime.UtcNow,
                ApprovedAtUtc = status == OrgChartVersionStatus.Draft ? null : approvedAt ?? new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc),
                ApprovedBy = status == OrgChartVersionStatus.Draft ? null : approvedBy,
                ConcurrencyToken = Guid.NewGuid()
            },
            Seats = seats ?? Array.Empty<OrgChartSeat>()
        };

    private static IReadOnlyList<OrgChartSeat> OneSeat(string id = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa")
        => new[] { Seat(Guid.Parse(id), "مدیر واحد", occupant: "آرمان شریفی", profile: "مدیر") };

    private static OrgChartSeat Seat(Guid id, string title, string? occupant, string? profile, Guid? reportsTo = null, int order = 0)
        => new()
        {
            SeatId = id,
            Title = title,
            OccupantEmployeeId = occupant == null ? null : Guid.NewGuid(),
            OccupantName = occupant,
            JobProfileTitle = profile,
            ReportsToSeatId = reportsTo,
            SortOrder = order
        };

    private static IReadOnlyList<OrgChartSeat> WideChart(int children)
    {
        var root = Guid.Parse("10000000-0000-0000-0000-000000000000");
        var seats = new List<OrgChartSeat> { Seat(root, "مدیر", "مدیر نمونه", "مدیر") };
        for (var i = 1; i <= children; i++)
        {
            seats.Add(Seat(Guid.Parse($"10000000-0000-0000-0000-{i:000000000000}"), "کارشناس " + i, i % 3 == 0 ? null : "کارمند " + i, "کارشناس", root, i));
        }

        return seats;
    }

    private static IReadOnlyList<OrgChartSeat> DeepChart(int depth)
    {
        var seats = new List<OrgChartSeat>();
        Guid? parent = null;
        for (var i = 0; i < depth; i++)
        {
            var id = Guid.Parse($"20000000-0000-0000-0000-{i:000000000000}");
            seats.Add(Seat(id, "سطح " + i, i == depth - 1 ? null : "نفر " + i, "نقش", parent, i));
            parent = id;
        }

        return seats;
    }

    private static IReadOnlyList<OrgChartSeat> ForestChart()
    {
        var a = Guid.Parse("30000000-0000-0000-0000-000000000001");
        var b = Guid.Parse("30000000-0000-0000-0000-000000000002");
        return new[]
        {
            Seat(a, "ریشه الف", "نفر الف", "مدیر", order: 0),
            Seat(Guid.Parse("30000000-0000-0000-0000-000000000011"), "زیر الف", "نفر الف۲", "کارشناس", a, 1),
            Seat(b, "ریشه ب", null, "مدیر", order: 1),
            Seat(Guid.Parse("30000000-0000-0000-0000-000000000021"), "زیر ب", "نفر ب۲", "کارشناس", b, 1)
        };
    }

    private static IReadOnlyList<OrgChartSeat> FifteenSeatChart()
    {
        var seats = new List<OrgChartSeat>();
        var root = Guid.Parse("40000000-0000-0000-0000-000000000000");
        seats.Add(Seat(root, "مدیرعامل واحد", "بهرام نادری", "مدیر ارشد"));
        for (var i = 1; i <= 4; i++)
        {
            var mid = Guid.Parse($"40000000-0000-0000-0000-{i:000000000000}");
            seats.Add(Seat(mid, "مدیر بخش " + i, i == 2 ? null : "مدیر " + i, "مدیر میانی", root, i));
            for (var j = 1; j <= 2; j++)
            {
                var n = 10 + i * 2 + j;
                var leaf = Guid.Parse($"40000000-0000-0000-0000-{n:000000000000}");
                seats.Add(Seat(leaf, "کارشناس " + i + "-" + j, (i + j) % 2 == 0 ? null : "کارشناس " + n, "کارشناس", mid, j));
            }
        }

        seats.Add(Seat(Guid.Parse("40000000-0000-0000-0000-000000000099"), "مشاور", null, "مشاور", root, 9));
        seats.Add(Seat(Guid.Parse("40000000-0000-0000-0000-000000000098"), "منشی", "سحر مرادی", "پشتیبان", root, 10));
        return seats;
    }

    private static IReadOnlyList<OrgChartSeat> HundredSeatChart()
    {
        var seats = new List<OrgChartSeat>();
        var root = Guid.Parse("50000000-0000-0000-0000-000000000000");
        seats.Add(Seat(root, "مدیر مجموعه", "فرهاد کاویانی", "مدیر"));
        var next = 1;
        var parents = new List<Guid> { root };
        while (seats.Count < 100)
        {
            var nextParents = new List<Guid>();
            foreach (var parent in parents)
            {
                for (var c = 0; c < 3 && seats.Count < 100; c++)
                {
                    var id = Guid.Parse($"50000000-0000-0000-0000-{next:000000000000}");
                    var vacant = next % 5 == 0;
                    seats.Add(Seat(id, "جایگاه " + next, vacant ? null : "شاغل " + next, "نقش " + next, parent, c));
                    nextParents.Add(id);
                    next++;
                }
            }

            parents = nextParents;
            if (parents.Count == 0)
                break;
        }

        return seats;
    }

    private sealed class NonSeekableWriteStream : Stream
    {
        private readonly Stream _inner;
        public NonSeekableWriteStream(Stream inner) => _inner = inner;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _inner.Flush();
            base.Dispose(disposing);
        }
    }
}
