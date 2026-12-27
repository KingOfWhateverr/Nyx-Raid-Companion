using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Hideout;

namespace NyxRaidCompanion.Server.Hideout;

// Soft-reflection bridge to HideoutCraftModifier (HCM v2.0+) per-profile recipe views.
// HCM never mutates HideoutTable.Production.Recipes in-place; instead it publishes a fresh
// ProfileView (with a new List<HideoutProduction>) into ProfileScope.Views on startup and
// whenever a user edits recipes live in /hcm.
[Injectable(InjectionType.Singleton)]
public sealed class HcmProfileScopeReader
{
    private const string ProfileScopeTypeName = "HideoutCraftModifier.Services.ProfileScope";
    private readonly Func<string, IReadOnlyList<HideoutProduction>?>? _overrideLookup;
    private readonly object _reflectionGate = new();
    private bool _reflectionResolved;
    private MemberInfo? _viewsMember;
    private volatile PropertyInfo? _recipesProperty;

    public HcmProfileScopeReader()
    {
    }

    internal HcmProfileScopeReader(Func<string, IReadOnlyList<HideoutProduction>?> overrideLookup)
    {
        _overrideLookup = overrideLookup;
    }

    public bool TryGetProfileRecipes(string? profileId, out IReadOnlyList<HideoutProduction>? recipes)
    {
        recipes = null;
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return false;
        }

        var trimmed = profileId.Trim();
        if (_overrideLookup is not null)
        {
            var found = _overrideLookup(trimmed);
            if (found is not null)
            {
                recipes = found;
                return true;
            }

            return false;
        }

        if (!MongoId.IsValidMongoId(trimmed))
        {
            return false;
        }

        try
        {
            if (!TryGetViewsDictionary(out var viewsDict) || viewsDict is null)
            {
                return false;
            }

            var mongoKey = new MongoId(trimmed.ToLowerInvariant());
            var profileView = viewsDict[mongoKey]
                ?? viewsDict[trimmed]
                ?? viewsDict[trimmed.ToLowerInvariant()];
            if (profileView is null)
            {
                foreach (DictionaryEntry entry in viewsDict)
                {
                    if (string.Equals(entry.Key?.ToString(), trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        profileView = entry.Value;
                        break;
                    }
                }
            }

            if (profileView is null)
            {
                return false;
            }

            var recipesProp = _recipesProperty
                ?? profileView.GetType().GetProperty("Recipes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (recipesProp is null)
            {
                return false;
            }

            _recipesProperty ??= recipesProp;
            if (recipesProp.GetValue(profileView) is IReadOnlyList<HideoutProduction> list)
            {
                recipes = list;
                return true;
            }

            return false;
        }
        catch
        {
            // Optional integration — never break vanilla Hideout/Crafting snapshots if HCM changes internals.
            return false;
        }
    }

    private bool TryGetViewsDictionary(out IDictionary? views)
    {
        views = null;
        MemberInfo? member;
        lock (_reflectionGate)
        {
            if (!_reflectionResolved)
            {
                _viewsMember = FindViewsMember();
                _reflectionResolved = true;
            }

            member = _viewsMember;
        }

        if (member is null)
        {
            return false;
        }

        var raw = member switch
        {
            FieldInfo field => field.GetValue(null),
            PropertyInfo prop => prop.GetValue(null),
            _ => null,
        };

        if (raw is IDictionary dict)
        {
            views = dict;
            return true;
        }

        return false;
    }

    private static MemberInfo? FindViewsMember()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var scopeType = assembly.GetType(ProfileScopeTypeName, throwOnError: false);
            if (scopeType is null)
            {
                continue;
            }

            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            return (MemberInfo?)scopeType.GetField("Views", flags)
                ?? scopeType.GetProperty("Views", flags);
        }

        return null;
    }
}
