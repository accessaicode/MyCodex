using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal static class OptionsSettingsComparer
    {
        internal static AppConfigSnapshot CloneForEdit(AppConfigSnapshot previous)
        {
            var serializer = new DataContractJsonSerializer(typeof(AppConfigSnapshot));
            using (var stream = new MemoryStream())
            {
                serializer.WriteObject(stream, previous ?? new AppConfigSnapshot());
                stream.Position = 0;
                return (AppConfigSnapshot)serializer.ReadObject(stream);
            }
        }

        internal static bool ApplyCustomApprovalChanges(AppConfigSnapshot config,
            CustomApprovalSettingsSnapshot initial, CustomApprovalSettingsSnapshot selected)
        {
            if (AreCustomApprovalSettingsEqual(initial, selected) ||
                AreCustomApprovalSettingsEqual(config.CustomApprovalSettings, selected)) return false;
            if (!AreCustomApprovalSettingsEqual(config.CustomApprovalSettings, initial))
                throw new InvalidOperationException(UiLocalization.Text("OptionsForm.CustomApprovalConflict",
                    "Custom approvals changed while Options was open. Reopen Options to review the latest permissions before saving."));
            config.CustomApprovalSettings = CloneCustomApprovalSettings(selected);
            return true;
        }

        internal static bool AreCustomApprovalSettingsEqual(
            CustomApprovalSettingsSnapshot left,
            CustomApprovalSettingsSnapshot right)
        {
            var leftValues = new HashSet<CustomApprovalPermissionKind>(
                left == null ? new CustomApprovalPermissionKind[0] : left.EnabledPermissions);
            var rightValues = new HashSet<CustomApprovalPermissionKind>(
                right == null ? new CustomApprovalPermissionKind[0] : right.EnabledPermissions);
            return leftValues.SetEquals(rightValues) &&
                AreCustomApprovalCommandPrefixesEqual(
                    left == null ? new string[0] : left.CommandPrefixes,
                    right == null ? new string[0] : right.CommandPrefixes);
        }

        internal static bool AreCustomApprovalCommandPrefixesEqual(
            IEnumerable<string> left,
            IEnumerable<string> right)
        {
            var leftPrefixes = HostSettingsPolicy.NormalizeCommandPrefixes(left);
            var rightPrefixes = HostSettingsPolicy.NormalizeCommandPrefixes(right);
            if (leftPrefixes.Count != rightPrefixes.Count)
            {
                return false;
            }

            for (var i = 0; i < leftPrefixes.Count; i++)
            {
                if (!string.Equals(leftPrefixes[i], rightPrefixes[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        internal static CustomApprovalSettingsSnapshot CloneCustomApprovalSettings(CustomApprovalSettingsSnapshot source)
        {
            return new CustomApprovalSettingsSnapshot
            {
                EnabledPermissions = new List<CustomApprovalPermissionKind>(
                    source == null ? new CustomApprovalPermissionKind[0] : source.EnabledPermissions),
                CommandPrefixes = HostSettingsPolicy.NormalizeCommandPrefixes(
                    source == null ? new string[0] : source.CommandPrefixes).ToList()
            };
        }

    }
}
