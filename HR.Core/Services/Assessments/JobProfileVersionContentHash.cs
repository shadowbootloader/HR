using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// اثر انگشت محتوای شناسنامه شغل برای تشخیص نسخه تکراری.
    /// ترتیب ردیف، فرهنگ ماشین و صفرهای انتهایی اعشار را نادیده می‌گیرد.
    /// شناسه ردیف شاخص و الزام شایستگی، شماره نسخه، تاریخ، نام عامل و وضعیت فعال در متن نیستند.
    /// </summary>
    internal static class JobProfileVersionContentHash
    {
        public const string FormatMarker = "v1";

        public static string Compute(
            JobProfile profile,
            IReadOnlyList<JobProfileKpi> kpis,
            IReadOnlyList<JobProfileCompetency> competencies)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(kpis);
            ArgumentNullException.ThrowIfNull(competencies);

            var text = BuildCanonicalText(profile, kpis, competencies);
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        internal static string BuildCanonicalText(
            JobProfile profile,
            IReadOnlyList<JobProfileKpi> kpis,
            IReadOnlyList<JobProfileCompetency> competencies)
        {
            var builder = new StringBuilder();
            builder.Append(FormatMarker);
            AppendGuid(builder, "JobProfileId", profile.Id);
            AppendString(builder, "Code", profile.Code);
            AppendString(builder, "Title", profile.Title);
            AppendString(builder, "JobFamily", profile.JobFamily);
            AppendString(builder, "CareerTrack", profile.CareerTrack);
            AppendInt(builder, "Level", profile.Level);
            AppendNullableString(builder, "Purpose", profile.Purpose);
            AppendNullableString(builder, "Responsibilities", profile.Responsibilities);
            AppendNullableString(builder, "AuthorityLimits", profile.AuthorityLimits);
            AppendNullableShort(builder, "DepartmentId", profile.DepartmentId);

            var orderedKpis = kpis
                .OrderBy(item => item.Code, StringComparer.Ordinal)
                .ThenBy(item => item.Title, StringComparer.Ordinal)
                .ThenBy(item => item.Dimension, StringComparer.Ordinal)
                .ThenBy(item => item.WeightPercent)
                .ThenBy(item => item.IsReverseScored)
                .ThenBy(item => item.TargetValue)
                .ThenBy(item => item.MinAcceptableValue)
                .ThenBy(item => item.MaxScoreValue)
                .ThenBy(item => item.DataSource, StringComparer.Ordinal)
                .ThenBy(item => item.Unit, StringComparer.Ordinal)
                .ThenBy(item => item.MissingDataPolicy, StringComparer.Ordinal)
                .ToList();
            AppendInt(builder, "KpiCount", orderedKpis.Count);
            for (var i = 0; i < orderedKpis.Count; i++)
            {
                var kpi = orderedKpis[i];
                var prefix = "Kpi" + i.ToString(CultureInfo.InvariantCulture) + ".";
                AppendString(builder, prefix + "Code", kpi.Code);
                AppendString(builder, prefix + "Title", kpi.Title);
                AppendString(builder, prefix + "Dimension", kpi.Dimension);
                AppendDecimal(builder, prefix + "WeightPercent", kpi.WeightPercent);
                AppendBool(builder, prefix + "IsReverseScored", kpi.IsReverseScored);
                AppendDecimal(builder, prefix + "TargetValue", kpi.TargetValue);
                AppendDecimal(builder, prefix + "MinAcceptableValue", kpi.MinAcceptableValue);
                AppendDecimal(builder, prefix + "MaxScoreValue", kpi.MaxScoreValue);
                AppendNullableString(builder, prefix + "DataSource", kpi.DataSource);
                AppendNullableString(builder, prefix + "Unit", kpi.Unit);
                AppendString(builder, prefix + "MissingDataPolicy", kpi.MissingDataPolicy);
            }

            var orderedCompetencies = competencies
                .OrderBy(item => item.CompetencyId)
                .ThenBy(item => item.RequiredLevel)
                .ThenBy(item => item.IsCritical)
                .ToList();
            AppendInt(builder, "CompetencyCount", orderedCompetencies.Count);
            for (var i = 0; i < orderedCompetencies.Count; i++)
            {
                var requirement = orderedCompetencies[i];
                var prefix = "Competency" + i.ToString(CultureInfo.InvariantCulture) + ".";
                AppendGuid(builder, prefix + "CompetencyId", requirement.CompetencyId);
                AppendInt(builder, prefix + "RequiredLevel", requirement.RequiredLevel);
                AppendBool(builder, prefix + "IsCritical", requirement.IsCritical);
            }

            return builder.ToString();
        }

        private static void AppendGuid(StringBuilder builder, string name, Guid value)
            => AppendEncoded(builder, name, "G:" + value.ToString("D"));

        private static void AppendInt(StringBuilder builder, string name, int value)
            => AppendEncoded(builder, name, "I:" + value.ToString(CultureInfo.InvariantCulture));

        private static void AppendBool(StringBuilder builder, string name, bool value)
            => AppendEncoded(builder, name, value ? "B:1" : "B:0");

        private static void AppendDecimal(StringBuilder builder, string name, decimal value)
            => AppendEncoded(builder, name, "D:" + FormatDecimal(value));

        private static void AppendNullableShort(StringBuilder builder, string name, short? value)
        {
            if (value is short number)
                AppendEncoded(builder, name, "H:" + number.ToString(CultureInfo.InvariantCulture));
            else
                AppendEncoded(builder, name, "N");
        }

        private static void AppendString(StringBuilder builder, string name, string? value)
            => AppendNullableString(builder, name, value);

        private static void AppendNullableString(StringBuilder builder, string name, string? value)
        {
            if (value == null)
            {
                AppendEncoded(builder, name, "N");
                return;
            }

            AppendEncoded(
                builder,
                name,
                "S:" + value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value);
        }

        private static void AppendEncoded(StringBuilder builder, string name, string encoded)
        {
            builder.Append('\n');
            builder.Append(name);
            builder.Append('=');
            builder.Append(encoded);
        }

        internal static string FormatDecimal(decimal value)
        {
            var text = value.ToString(CultureInfo.InvariantCulture);
            if (text.Contains('.'))
                text = text.TrimEnd('0').TrimEnd('.');
            return text.Length == 0 || text == "-0" ? "0" : text;
        }
    }
}
