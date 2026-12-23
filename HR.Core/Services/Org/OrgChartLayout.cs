namespace HR.Services.Org
{
    public enum OrgChartViewMode
    {
        Both = 0,
        Positions = 1,
        People = 2
    }

    public sealed class OrgDepartmentInput
    {
        public short Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public short? ParentId { get; init; }
        public string? LogoPath { get; init; }
        public Guid? ManagerId { get; init; }
        public string? ManagerName { get; init; }
    }

    public sealed class OrgPersonInput
    {
        public Guid EmployeeId { get; init; }
        public short? DepartmentId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string? Position { get; init; }
        public string? PhotoPath { get; init; }
        public bool IsDeleted { get; init; }
    }

    public sealed class OrgPositionInput
    {
        public Guid Id { get; init; }
        public short DepartmentId { get; init; }
        public string Title { get; init; } = string.Empty;
        public Guid? JobProfileId { get; init; }
        public string? JobProfileTitle { get; init; }
        public Guid? ReportsToPositionId { get; init; }
        public Guid? OccupantEmployeeId { get; init; }
        public string? OccupantName { get; init; }
        public string? OccupantPhotoPath { get; init; }
        public int SortOrder { get; init; }
        public bool IsVacant => OccupantEmployeeId == null;
    }

    public sealed class OrgBox
    {
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string Kind { get; set; } = "department";
        public string? LogoPath { get; set; }
        public short? DepartmentId { get; init; }
        public Guid? EmployeeId { get; init; }
        public Guid? PositionId { get; init; }
        public List<OrgBox> Children { get; } = new();
    }

    /// <summary>
    /// چارت بالا به پایین: همیشه یک ریشهٔ «ستاد مرکزی».
    /// هر دپارتمان یک گره است و نیروهایش (مدیر اول) زیر همان گره می‌آیند، بعد زیرمجموعه‌ها.
    /// جایگاه‌های رسمی و افراد بدون جایگاه هم در حالت ترکیبی دیده می‌شوند.
    /// </summary>
    public static class OrgChartLayout
    {
        public const string HeadquartersTitle = "ستاد مرکزی";
        public const string VacantLabel = "جایگاه خالی";
        public const string UnassignedLabel = "بدون جایگاه رسمی";

        public static OrgBox Build(
            IEnumerable<OrgDepartmentInput> departments,
            IEnumerable<OrgPersonInput>? people = null,
            short? focusDepartmentId = null)
            => Build(departments, people, focusDepartmentId, positions: null, viewMode: OrgChartViewMode.Both);

        public static OrgBox Build(
            IEnumerable<OrgDepartmentInput> departments,
            IEnumerable<OrgPersonInput>? people,
            short? focusDepartmentId,
            IEnumerable<OrgPositionInput>? positions,
            OrgChartViewMode viewMode = OrgChartViewMode.Both)
        {
            var list = departments.ToList();
            var staff = (people ?? Array.Empty<OrgPersonInput>()).Where(person => !person.IsDeleted).ToList();
            var seats = (positions ?? Array.Empty<OrgPositionInput>()).ToList();
            var placed = new HashSet<short>();

            if (focusDepartmentId is short focus)
            {
                var department = list.FirstOrDefault(item => item.Id == focus);
                if (department == null)
                    return new OrgBox { Title = "دپارتمان", Subtitle = "یافت نشد", Kind = "empty" };
                return DepartmentBox(department, list, staff, seats, placed, viewMode);
            }

            var headquarters = list.FirstOrDefault(item => item.Title == HeadquartersTitle && item.ParentId == null)
                ?? list.FirstOrDefault(item => item.Title == HeadquartersTitle);

            OrgBox root;
            if (headquarters == null)
            {
                root = new OrgBox
                {
                    Title = HeadquartersTitle,
                    Subtitle = "ریشه سازمان",
                    Kind = "root"
                };
            }
            else
            {
                root = DepartmentBox(headquarters, list, staff, seats, placed, viewMode);
            }

            foreach (var department in list.OrderBy(item => item.Title))
            {
                if (placed.Contains(department.Id)) continue;
                if (department.ParentId is short parent && list.Any(item => item.Id == parent))
                    continue;
                root.Children.Add(DepartmentBox(department, list, staff, seats, placed, viewMode));
            }

            return root;
        }

        public static OrgChartSnapshot ForSubtree(OrgChartSnapshot snapshot, short departmentId)
        {
            var parentById = snapshot.Departments.ToDictionary(item => item.Id, item => item.ParentId);
            if (!parentById.ContainsKey(departmentId))
            {
                return new OrgChartSnapshot
                {
                    Departments = Array.Empty<OrgDepartmentInput>(),
                    People = Array.Empty<OrgPersonInput>(),
                    Positions = Array.Empty<OrgPositionInput>()
                };
            }

            var subtree = Data.DepartmentHierarchy.CollectSubtree(parentById, departmentId);
            return new OrgChartSnapshot
            {
                Departments = snapshot.Departments.Where(item => subtree.Contains(item.Id)).ToList(),
                People = snapshot.People.Where(item => item.DepartmentId is short id && subtree.Contains(id)).ToList(),
                Positions = snapshot.Positions.Where(item => subtree.Contains(item.DepartmentId)).ToList()
            };
        }

        private static OrgBox DepartmentBox(
            OrgDepartmentInput department,
            IReadOnlyList<OrgDepartmentInput> all,
            IReadOnlyList<OrgPersonInput> people,
            IReadOnlyList<OrgPositionInput> positions,
            HashSet<short> placed,
            OrgChartViewMode viewMode)
        {
            var node = new OrgBox
            {
                Title = department.Title,
                Kind = department.Title == HeadquartersTitle ? "root" : "department",
                LogoPath = department.LogoPath,
                DepartmentId = department.Id
            };
            if (!placed.Add(department.Id))
            {
                node.Subtitle = "حلقه در ساختار";
                return node;
            }

            var staff = people.Where(person => person.DepartmentId == department.Id).OrderBy(person => person.Name).ToList();
            var seats = positions.Where(position => position.DepartmentId == department.Id).ToList();
            var manager = department.ManagerId is Guid managerId
                ? staff.FirstOrDefault(person => person.EmployeeId == managerId)
                : null;
            var managerPhoto = department.ManagerId is Guid photoManagerId
                ? people.FirstOrDefault(person => person.EmployeeId == photoManagerId)?.PhotoPath
                : null;

            var showPeople = viewMode != OrgChartViewMode.Positions || seats.Count == 0;
            var showPositions = viewMode != OrgChartViewMode.People && seats.Count > 0;

            if (showPeople)
            {
                if (manager != null)
                    node.Children.Add(PersonBox(manager, "مدیر"));
                else if (!string.IsNullOrWhiteSpace(department.ManagerName))
                    node.Children.Add(new OrgBox
                    {
                        Title = department.ManagerName.Trim(),
                        Subtitle = "مدیر",
                        Kind = "person",
                        LogoPath = managerPhoto
                    });
            }

            var occupied = new HashSet<Guid>();
            if (showPositions)
            {
                foreach (var seat in seats)
                {
                    if (seat.OccupantEmployeeId is Guid occupantId)
                        occupied.Add(occupantId);
                }

                foreach (var seat in RootPositions(seats))
                    node.Children.Add(PositionBox(seat, seats));
            }

            if (showPeople)
            {
                foreach (var person in staff.Where(person => manager == null || person.EmployeeId != manager.EmployeeId))
                {
                    if (showPositions && occupied.Contains(person.EmployeeId))
                        continue;
                    var subtitle = string.IsNullOrWhiteSpace(person.Position) ? "کارمند" : person.Position.Trim();
                    if (showPositions)
                        subtitle = UnassignedLabel + " · " + subtitle;
                    node.Children.Add(PersonBox(person, subtitle));
                }
            }

            foreach (var child in all.Where(item => item.ParentId == department.Id && item.Id != department.Id).OrderBy(item => item.Title))
                node.Children.Add(DepartmentBox(child, all, people, positions, placed, viewMode));

            var managerLabel = string.IsNullOrWhiteSpace(department.ManagerName) ? "بدون مدیر" : "مدیر: " + department.ManagerName.Trim();
            var vacant = seats.Count(seat => seat.IsVacant);
            node.Subtitle = seats.Count == 0
                ? managerLabel + " · " + staff.Count + " نفر"
                : managerLabel + " · " + staff.Count + " نفر · " + seats.Count + " جایگاه" + (vacant == 0 ? "" : " · " + vacant + " خالی");
            return node;
        }

        private static IEnumerable<OrgPositionInput> RootPositions(IReadOnlyList<OrgPositionInput> seats)
        {
            var ids = seats.Select(item => item.Id).ToHashSet();
            return seats
                .Where(item => item.ReportsToPositionId is not Guid parent || !ids.Contains(parent) || parent == item.Id)
                .OrderBy(item => item.SortOrder)
                .ThenBy(item => item.Title);
        }

        private static OrgBox PositionBox(OrgPositionInput seat, IReadOnlyList<OrgPositionInput> seats, HashSet<Guid>? seen = null)
        {
            seen ??= new HashSet<Guid>();
            if (!seen.Add(seat.Id))
            {
                return new OrgBox
                {
                    Title = seat.Title,
                    Subtitle = "حلقه در جایگاه‌ها",
                    Kind = "vacant",
                    PositionId = seat.Id
                };
            }

            var reports = seat.ReportsToPositionId is Guid parentId
                ? seats.FirstOrDefault(item => item.Id == parentId)
                : null;
            var occupant = seat.IsVacant
                ? VacantLabel
                : (string.IsNullOrWhiteSpace(seat.OccupantName) ? "متصدی" : seat.OccupantName.Trim());
            var profile = string.IsNullOrWhiteSpace(seat.JobProfileTitle) ? null : seat.JobProfileTitle.Trim();
            var subtitle = occupant;
            if (profile != null)
                subtitle += " · " + profile;
            if (reports != null)
                subtitle += " · گزارش به " + reports.Title;

            var box = new OrgBox
            {
                Title = seat.Title,
                Subtitle = subtitle,
                Kind = seat.IsVacant ? "vacant" : "position",
                LogoPath = seat.IsVacant ? null : seat.OccupantPhotoPath,
                EmployeeId = seat.OccupantEmployeeId,
                PositionId = seat.Id
            };

            foreach (var child in seats.Where(item => item.ReportsToPositionId == seat.Id && item.Id != seat.Id).OrderBy(item => item.SortOrder).ThenBy(item => item.Title))
                box.Children.Add(PositionBox(child, seats, seen));
            return box;
        }

        private static OrgBox PersonBox(OrgPersonInput person, string subtitle)
            => new()
            {
                Title = person.Name,
                Subtitle = subtitle,
                Kind = "person",
                LogoPath = person.PhotoPath,
                EmployeeId = person.EmployeeId
            };
    }
}
