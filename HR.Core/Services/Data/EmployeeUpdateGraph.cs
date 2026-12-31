using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Data
{
    /// <summary>
    /// Detached copy of an employee update payload. Borrowed-context isolation
    /// parks and reverts tracked instances before <c>UpdateAsync</c> copies values,
    /// so the write must read from a snapshot taken before that park.
    /// </summary>
    internal static class EmployeeUpdateGraph
    {
        public static Employee Clone(Employee source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));

            return new Employee
            {
                EmployeeId = source.EmployeeId,
                FirstName = source.FirstName,
                LastName = source.LastName,
                FatherName = source.FatherName,
                NationalCode = source.NationalCode,
                BirthCertificateNumber = source.BirthCertificateNumber,
                BirthDate = source.BirthDate,
                IssueDate = source.IssueDate,
                Email = source.Email,
                ChildrenCount = source.ChildrenCount,
                InsuranceNumber = source.InsuranceNumber,
                Description = source.Description,
                IsDeleted = source.IsDeleted,
                GenderId = source.GenderId,
                MaritalStatusId = source.MaritalStatusId,
                MilitaryStatusId = source.MilitaryStatusId,
                ExemptionTypeId = source.ExemptionTypeId,
                ExemptionReasonId = source.ExemptionReasonId,
                ReligionId = source.ReligionId,
                DenominationId = source.DenominationId,
                IssueNode = CloneNode(source.IssueNode),
                BirthNode = CloneNode(source.BirthNode),
                ResidenceNode = CloneNode(source.ResidenceNode),
                Supplement = source.Supplement == null ? null : CloneSupplement(source.Supplement, source.EmployeeId),
                SelfAssessment = source.SelfAssessment == null ? null : CloneSelfAssessment(source.SelfAssessment, source.EmployeeId),
                Educations = source.Educations.Select(item => CloneEducation(item, source.EmployeeId)).ToList(),
                Courses = source.Courses.Select(item => CloneCourse(item, source.EmployeeId)).ToList(),
                BankAccounts = source.BankAccounts.Select(item => CloneBankAccount(item, source.EmployeeId)).ToList(),
                PhoneNumbers = source.PhoneNumbers.Select(item => ClonePhone(item, source.EmployeeId)).ToList(),
                RelatedPersons = source.RelatedPersons.Select(item => CloneRelatedPerson(item, source.EmployeeId)).ToList(),
                Languages = source.Languages.Select(item => CloneLanguage(item, source.EmployeeId)).ToList(),
                Softwares = source.Softwares.Select(item => CloneSoftware(item, source.EmployeeId)).ToList(),
                EmploymentHistories = source.EmploymentHistories.Select(item => CloneHistory(item, source.EmployeeId)).ToList(),
                Citizenships = source.Citizenships.Select(item => CloneCitizenship(item, source.EmployeeId)).ToList(),
                ForeignTravels = source.ForeignTravels.Select(item => CloneTravel(item, source.EmployeeId)).ToList(),
                ForeignRelatives = source.ForeignRelatives.Select(item => CloneForeignRelative(item, source.EmployeeId)).ToList(),
                ForeignCooperations = source.ForeignCooperations.Select(item => CloneCooperation(item, source.EmployeeId)).ToList(),
                OrganizationCooperations = source.OrganizationCooperations.Select(item => CloneOrgCooperation(item, source.EmployeeId)).ToList(),
                OtherActivities = source.OtherActivities.Select(item => CloneActivity(item, source.EmployeeId)).ToList(),
                SacrificeRecords = source.SacrificeRecords.Select(item => CloneSacrifice(item, source.EmployeeId)).ToList(),
                HiringRecords = source.HiringRecords.Select(item => CloneHiring(item, source.EmployeeId)).ToList(),
                BackgroundRecords = source.BackgroundRecords.Select(item => CloneBackground(item, source.EmployeeId)).ToList(),
                Addresses = source.Addresses.Select(item => CloneAddress(item, source.EmployeeId)).ToList(),
                PersonFiles = source.PersonFiles.Select(item => CloneFile(item, source.EmployeeId)).ToList(),
                Abilities = source.Abilities.Select(item => CloneAbility(item, source.EmployeeId)).ToList(),
                WorkInterests = source.WorkInterests.Select(item => CloneInterest(item, source.EmployeeId)).ToList()
            };
        }

        private static HierarchyId? CloneNode(HierarchyId? node)
            => node == null ? null : HierarchyId.Parse(node.ToString());

        private static EmployeeSupplement CloneSupplement(EmployeeSupplement source, Guid employeeId) => new()
        {
            EmployeeSupplementId = source.EmployeeSupplementId,
            EmployeeId = employeeId,
            PositionTitle = source.PositionTitle,
            InsuranceTypeId = source.InsuranceTypeId,
            CooperationTypeId = source.CooperationTypeId,
            StartDate = source.StartDate,
            EndDate = source.EndDate,
            Salary = source.Salary,
            BankAccountId = source.BankAccountId,
            ResumeFileId = source.ResumeFileId,
            PersonnelCode = source.PersonnelCode,
            DepartmentId = source.DepartmentId,
            DirectManagerEmployeeId = source.DirectManagerEmployeeId,
            MatrixManagerEmployeeId = source.MatrixManagerEmployeeId
        };

        private static EmployeeSelfAssessment CloneSelfAssessment(EmployeeSelfAssessment source, Guid employeeId) => new()
        {
            EmployeeSelfAssessmentId = source.EmployeeSelfAssessmentId,
            EmployeeId = employeeId,
            Discipline = source.Discipline,
            Speed = source.Speed,
            Effort = source.Effort,
            Negotiation = source.Negotiation,
            Patience = source.Patience,
            Creativity = source.Creativity,
            Punctuality = source.Punctuality,
            Teamwork = source.Teamwork,
            Accuracy = source.Accuracy,
            Planning = source.Planning,
            Description = source.Description
        };

        private static Education CloneEducation(Education source, Guid employeeId) => new()
        {
            EducationId = source.EducationId,
            EmployeeId = employeeId,
            StatusId = source.StatusId,
            DegreeId = source.DegreeId,
            FieldOfStudy = source.FieldOfStudy,
            InstitutionName = source.InstitutionName,
            GPA = source.GPA,
            StartDate = source.StartDate,
            EndDate = source.EndDate,
            ThesisTitle = source.ThesisTitle,
            Description = source.Description,
            EducationLocationNode = CloneNode(source.EducationLocationNode),
            CertificateFileId = source.CertificateFileId
        };

        private static Course CloneCourse(Course source, Guid employeeId) => new()
        {
            CourseId = source.CourseId,
            EmployeeId = employeeId,
            Title = source.Title,
            InstitutionName = source.InstitutionName,
            DurationHours = source.DurationHours,
            Description = source.Description,
            CertificateFileId = source.CertificateFileId
        };

        private static BankAccount CloneBankAccount(BankAccount source, Guid employeeId) => new()
        {
            BankAccountId = source.BankAccountId,
            EmployeeId = employeeId,
            BankId = source.BankId,
            AccountNumber = source.AccountNumber,
            Sheba = source.Sheba,
            CardNumber = source.CardNumber,
            AccountTypeId = source.AccountTypeId,
            Description = source.Description
        };

        private static PhoneNumber ClonePhone(PhoneNumber source, Guid employeeId) => new()
        {
            PhoneNumberId = source.PhoneNumberId,
            EmployeeId = employeeId,
            RelatedPersonId = source.RelatedPersonId,
            Number = source.Number,
            OwnerFirstName = source.OwnerFirstName,
            OwnerLastName = source.OwnerLastName,
            PhoneNumberStatus = source.PhoneNumberStatus,
            PhoneNumberType = source.PhoneNumberType,
            StartDate = source.StartDate,
            EndDate = source.EndDate,
            Description = source.Description
        };

        private static RelatedPerson CloneRelatedPerson(RelatedPerson source, Guid employeeId) => new()
        {
            RelatedPersonId = source.RelatedPersonId,
            EmployeeId = employeeId,
            FirstName = source.FirstName,
            LastName = source.LastName,
            FatherName = source.FatherName,
            NationalCode = source.NationalCode,
            BirthCertificateNumber = source.BirthCertificateNumber,
            BirthDate = source.BirthDate,
            IssueDate = source.IssueDate,
            JobTitle = source.JobTitle,
            Relationship = source.Relationship,
            Description = source.Description,
            PersonRole = source.PersonRole,
            PhoneNumber = source.PhoneNumber,
            Address = source.Address,
            IssueCity = CloneNode(source.IssueCity),
            BirthCity = CloneNode(source.BirthCity),
            ForeignCooperations = source.ForeignCooperations.Select(item => CloneCooperation(item, employeeId, source.RelatedPersonId)).ToList()
        };

        private static EmployeeLanguage CloneLanguage(EmployeeLanguage source, Guid employeeId) => new()
        {
            EmployeeLanguageId = source.EmployeeLanguageId,
            EmployeeId = employeeId,
            LanguageId = source.LanguageId,
            ReadingLevelId = source.ReadingLevelId,
            WritingLevelId = source.WritingLevelId,
            ComprehensionLevelId = source.ComprehensionLevelId,
            SpeakingLevelId = source.SpeakingLevelId,
            Description = source.Description,
            CertificateFileId = source.CertificateFileId
        };

        private static EmployeeSoftware CloneSoftware(EmployeeSoftware source, Guid employeeId) => new()
        {
            EmployeeSoftwareId = source.EmployeeSoftwareId,
            EmployeeId = employeeId,
            SoftwareId = source.SoftwareId,
            SkillLevelId = source.SkillLevelId,
            Description = source.Description,
            CertificateFileId = source.CertificateFileId
        };

        private static EmploymentHistory CloneHistory(EmploymentHistory source, Guid employeeId) => new()
        {
            EmploymentHistoryId = source.EmploymentHistoryId,
            EmployeeId = employeeId,
            WorkplaceName = source.WorkplaceName,
            JobTitle = source.JobTitle,
            PhoneNumber = source.PhoneNumber,
            StartDate = source.StartDate,
            EndDate = source.EndDate,
            EndReasonId = source.EndReasonId,
            Description = source.Description
        };

        private static Citizenship CloneCitizenship(Citizenship source, Guid employeeId) => new()
        {
            CitizenshipId = source.CitizenshipId,
            EmployeeId = employeeId,
            RelatedPersonId = source.RelatedPersonId,
            CountryId = source.CountryId,
            CitizenshipReasonId = source.CitizenshipReasonId,
            StartDate = source.StartDate,
            Description = source.Description
        };

        private static ForeignTravel CloneTravel(ForeignTravel source, Guid employeeId) => new()
        {
            ForeignTravelId = source.ForeignTravelId,
            EmployeeId = employeeId,
            TravelReasonId = source.TravelReasonId,
            DepartureDate = source.DepartureDate,
            ReturnDate = source.ReturnDate,
            TransportTypeId = source.TransportTypeId,
            Description = source.Description,
            GeoOrigin = CloneNode(source.GeoOrigin),
            GeoDestination = CloneNode(source.GeoDestination)
        };

        private static ForeignRelative CloneForeignRelative(ForeignRelative source, Guid employeeId) => new()
        {
            ForeignRelativeId = source.ForeignRelativeId,
            EmployeeId = employeeId,
            FirstName = source.FirstName,
            LastName = source.LastName,
            AbroadReasonId = source.AbroadReasonId,
            StartDate = source.StartDate,
            Description = source.Description,
            GeoLocation = CloneNode(source.GeoLocation)
        };

        private static ForeignCooperation CloneCooperation(ForeignCooperation source, Guid employeeId, Guid? relatedPersonId = null) => new()
        {
            ForeignCooperationId = source.ForeignCooperationId,
            EmployeeId = relatedPersonId == null ? employeeId : source.EmployeeId,
            RelatedPersonId = relatedPersonId ?? source.RelatedPersonId,
            StartDate = source.StartDate,
            EndDate = source.EndDate,
            CenterName = source.CenterName,
            CenterTypeId = source.CenterTypeId,
            Description = source.Description
        };

        private static OrganizationCooperation CloneOrgCooperation(OrganizationCooperation source, Guid employeeId) => new()
        {
            OrganizationCooperationId = source.OrganizationCooperationId,
            EmployeeId = employeeId,
            OrganizationName = source.OrganizationName,
            SectorTypeId = source.SectorTypeId,
            Description = source.Description
        };

        private static OtherActivity CloneActivity(OtherActivity source, Guid employeeId) => new()
        {
            OtherActivityId = source.OtherActivityId,
            EmployeeId = employeeId,
            Title = source.Title,
            ExecutionPlace = source.ExecutionPlace,
            Description = source.Description
        };

        private static SacrificeRecord CloneSacrifice(SacrificeRecord source, Guid employeeId) => new()
        {
            SacrificeRecordId = source.SacrificeRecordId,
            EmployeeId = employeeId,
            SacrificeRelationshipId = source.SacrificeRelationshipId,
            SacrificeTypeId = source.SacrificeTypeId,
            Amount = source.Amount,
            AmountUnitId = source.AmountUnitId,
            Description = source.Description,
            RelatedPersonId = source.RelatedPersonId
        };

        private static HiringRecord CloneHiring(HiringRecord source, Guid employeeId) => new()
        {
            HiringRecordId = source.HiringRecordId,
            EmployeeId = employeeId,
            SectorTypeId = source.SectorTypeId,
            OrganizationName = source.OrganizationName,
            HiringResultId = source.HiringResultId,
            Description = source.Description
        };

        private static BackgroundRecord CloneBackground(BackgroundRecord source, Guid employeeId) => new()
        {
            BackgroundRecordId = source.BackgroundRecordId,
            EmployeeId = employeeId,
            RelatedPersonId = source.RelatedPersonId,
            RecordTypeId = source.RecordTypeId,
            Title = source.Title,
            Description = source.Description
        };

        private static Address CloneAddress(Address source, Guid employeeId) => new()
        {
            AddressId = source.AddressId,
            EmployeeId = employeeId,
            RelatedPersonId = source.RelatedPersonId,
            PostalCode = source.PostalCode,
            Title = source.Title,
            AddressText = source.AddressText
        };

        private static PersonFile CloneFile(PersonFile source, Guid employeeId) => new()
        {
            PersonFileId = source.PersonFileId,
            EmployeeId = employeeId,
            RelatedPersonId = source.RelatedPersonId,
            FileTypeId = source.FileTypeId,
            FileAddress = source.FileAddress,
            FileSize = source.FileSize
        };

        private static EmployeeAbility CloneAbility(EmployeeAbility source, Guid employeeId) => new()
        {
            EmployeeAbilityId = source.EmployeeAbilityId,
            EmployeeId = employeeId,
            AbilityId = source.AbilityId,
            SkillLevelId = source.SkillLevelId,
            Description = source.Description
        };

        private static EmployeeWorkInterest CloneInterest(EmployeeWorkInterest source, Guid employeeId) => new()
        {
            EmployeeWorkInterestId = source.EmployeeWorkInterestId,
            EmployeeId = employeeId,
            InterestLevelId = source.InterestLevelId,
            Title = source.Title,
            Description = source.Description
        };
    }
}
