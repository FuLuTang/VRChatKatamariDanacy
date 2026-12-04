using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using VRC.Udon;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The one way editor code here reads an UdonSharp behaviour's instance variable table
    /// (the backing <c>UdonBehaviour</c>'s <c>publicVariables</c>), and one-line descriptions
    /// of a field's proxy value, serialized value and table value.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why this exists. <c>CopyProxyToUdon</c> reports nothing when it does not move a value,
    /// and a field missing from the table is skipped silently, so the assembler reads the table
    /// back (<c>Labs/README.md</c>, "two tables").
    /// </para>
    /// <para>
    /// <c>publicVariables</c> is a public member of <c>UdonBehaviour</c> in SDK 3.10.5 and is
    /// used as one. An earlier version fetched it with a non-public reflection lookup, which
    /// returns null for a public member: every read then answered "missing" and the read-back
    /// checks that skipped on a null table passed without checking anything.
    /// </para>
    /// </remarks>
    internal static class UdonVariableAccess
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public
            | BindingFlags.NonPublic;

        /// <summary>The proxy's backing table, or null when it has no backing behaviour.</summary>
        public static IUdonVariableTable TableOf(UdonSharpBehaviour proxy)
        {
            if (proxy == null) return null;
            UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(proxy);
            return backing == null ? null : backing.publicVariables;
        }

        /// <summary>Reads a variable from the proxy's table; false when there is no table or no such symbol.</summary>
        public static bool TryRead(UdonSharpBehaviour proxy, string name, out object value)
        {
            value = null;
            IUdonVariableTable table = TableOf(proxy);
            return table != null && table.TryGetVariableValue(name, out value);
        }

        /// <summary>
        /// True when the owner's Udon table holds <paramref name="target"/>'s backing UdonBehaviour under
        /// <paramref name="field"/> (a reference to another UdonSharp behaviour is stored as its backing behaviour).
        /// </summary>
        public static bool ReferenceIsBacking(UdonSharpBehaviour owner, string field, UdonSharpBehaviour target)
        {
            if (target == null) return false;
            UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(target);
            object value;
            return backing != null && TryRead(owner, field, out value) && (value as UdonBehaviour) == backing;
        }

        /// <summary>
        /// 数组字段回读是否与期望一致（纯函数）。<paramref name="found"/> 是变量表里有没有这个名字，
        /// <paramref name="read"/> 是读到的值。期望非空：必须找到、是数组、长度与逐项都相等；
        /// 期望为空：没找到、null、空数组都算一致（Udon 会把空的序列化数组表现为缺名或 null），
        /// 读到非空数组则不一致。
        /// </summary>
        public static bool ArrayReadBackMatches(bool found, object read, Array expected)
        {
            if (expected == null) return false;
            if (expected.Length == 0)
            {
                if (!found || read == null) return true;
                return read is Array none && none.Length == 0;
            }
            if (!found || !(read is Array actual) || actual.Length != expected.Length) return false;
            for (int i = 0; i < actual.Length; i++)
                if (!Equals(actual.GetValue(i), expected.GetValue(i))) return false;
            return true;
        }

        /// <summary>读代理的 Udon 表里的数组字段并与期望比较，规则见 <see cref="ArrayReadBackMatches"/>。</summary>
        public static bool ArrayFieldMatches(UdonSharpBehaviour proxy, string name, Array expected)
        {
            object read;
            bool found = TryRead(proxy, name, out read);
            return ArrayReadBackMatches(found, read, expected);
        }

        /// <summary>
        /// The names among <paramref name="names"/> that the proxy's table does not hold.
        /// Null when the proxy has no table at all (no backing behaviour yet).
        /// </summary>
        public static List<string> MissingNames(UdonSharpBehaviour proxy, string[] names)
        {
            IUdonVariableTable table = TableOf(proxy);
            if (table == null) return null;
            var missing = new List<string>();
            for (int i = 0; i < names.Length; i++)
            {
                object value;
                if (!table.TryGetVariableValue(names[i], out value)) missing.Add(names[i]);
            }
            return missing;
        }

        /// <summary>
        /// The exported program symbols that the variable table does not hold, in program order
        /// (pure; the table-side names include UdonSharp's internal ones, which are never exported).
        /// </summary>
        public static List<string> MissingSymbols(IEnumerable<string> exported, ICollection<string> present)
        {
            var missing = new List<string>();
            if (exported == null) return missing;
            foreach (string name in exported)
            {
                if (present == null || !present.Contains(name)) missing.Add(name);
            }
            return missing;
        }

        /// <summary>
        /// True when a cached field-type lookup no longer matches the program's field definitions: a
        /// defined field is missing from the cache or has another type there (pure).
        /// </summary>
        public static bool TypeCacheIsStale(IList<string> definedNames, IList<Type> definedTypes,
            IDictionary<string, Type> cached)
        {
            if (definedNames == null || definedNames.Count == 0) return false;
            if (cached == null) return true;
            for (int i = 0; i < definedNames.Count; i++)
            {
                Type type;
                if (!cached.TryGetValue(definedNames[i], out type)) return true;
                if (definedTypes != null && i < definedTypes.Count && type != definedTypes[i]) return true;
            }
            return false;
        }

        private const string StorageCacheField = "_variableTypeLookup";

        /// <summary>
        /// Drops UdonSharp's per-program field-type cache of this proxy's program when it is stale.
        /// Returns true when it dropped one, false when the cache was fine or absent, null when the
        /// cache could not be inspected (no backing behaviour, or the package changed its internals).
        /// </summary>
        /// <remarks>
        /// <c>UdonVariableStorageInterface.GetElementType</c> builds a <c>static</c> dictionary
        /// {program asset -> {field name -> type}} from <c>programAsset.fieldDefinitions</c> the first
        /// time any copy touches that program, and never updates it (UdonVariableStorageInterface.cs:106-126;
        /// the field is private static). A field added by a later U# compile in the same editor session is
        /// then absent: <c>GetElementStorage</c> returns null (:133-139), and writing a U# behaviour field
        /// into it dereferences that null at UdonSharpBehaviourSerializer.cs:124. A domain reload clears the
        /// cache; this clears just the one entry without one.
        /// </remarks>
        public static bool? RefreshStorageTypeCache(UdonSharpBehaviour proxy)
        {
            if (proxy == null) return null;
            UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(proxy);
            var asset = backing == null ? null : backing.programSource as UdonSharpProgramAsset;
            if (asset == null || asset.fieldDefinitions == null) return null;
            FieldInfo field = typeof(UdonSharp.Serialization.UdonVariableStorageInterface)
                .GetField(StorageCacheField, BindingFlags.Static | BindingFlags.NonPublic);
            var lookup = field == null ? null : field.GetValue(null) as IDictionary;
            if (lookup == null) return null;
            if (!lookup.Contains(asset)) return false;

            var names = new List<string>();
            var types = new List<Type>();
            foreach (FieldDefinition definition in asset.fieldDefinitions.Values)
            {
                names.Add(definition.Name);
                types.Add(definition.SystemType);
            }
            var cached = lookup[asset] as IDictionary<string, Type>;
            if (!TypeCacheIsStale(names, types, cached)) return false;
            lookup.Remove(asset);
            return true;
        }

        /// <summary>
        /// Adds a default-valued variable to the proxy's backing table for every symbol its program
        /// exports and the table lacks; extra table entries are left alone. Returns the added names
        /// (empty when the table was complete), or null when there is no backing behaviour or program.
        /// </summary>
        /// <remarks>
        /// A scene copied from an older build carries behaviours whose table predates fields added
        /// since; <c>CopyProxyToUdon</c> then throws a NullReferenceException at the missing
        /// variable's storage (UdonSharpBehaviourSerializer.cs:124). U#'s own inspector fills the
        /// table the same way: UdonProgramAsset.cs:218-226 (<c>TryGetVariableType</c> then
        /// <c>TryAddVariable(CreateUdonVariable(...))</c>) and :280-284 (<c>Activator.CreateInstance(
        /// typeof(UdonVariable&lt;&gt;).MakeGenericType(type), symbolName, value)</c>); the symbol list is
        /// <c>IUdonSymbolTable.GetExportedSymbols()</c> / <c>GetSymbolType</c> (UdonSharpProgramAsset.cs:186).
        /// </remarks>
        public static List<string> EnsureProgramVariables(UdonSharpBehaviour proxy)
        {
            if (proxy == null) return null;
            UdonBehaviour backing = UdonSharpEditorUtility.GetBackingUdonBehaviour(proxy);
            if (backing == null || backing.publicVariables == null) return null;
            var asset = backing.programSource as UdonSharpProgramAsset;
            IUdonProgram program = asset == null ? null : asset.GetRealProgram();
            if (program == null || program.SymbolTable == null) return null;

            IUdonSymbolTable symbols = program.SymbolTable;
            var exported = new List<string>();
            foreach (string name in symbols.GetExportedSymbols()) exported.Add(name);
            var present = new HashSet<string>();
            foreach (string name in backing.publicVariables.VariableSymbols) present.Add(name);

            var added = new List<string>();
            foreach (string name in MissingSymbols(exported, present))
            {
                Type type = symbols.GetSymbolType(name);
                object value = type.IsValueType ? Activator.CreateInstance(type) : null;
                var variable = (IUdonVariable)Activator.CreateInstance(
                    typeof(UdonVariable<>).MakeGenericType(type), name, value);
                if (backing.publicVariables.TryAddVariable(variable)) added.Add(name);
            }
            if (added.Count > 0) EditorUtility.SetDirty(backing);
            return added;
        }

        /// <summary>
        /// One line: the proxy's in-memory field, its serialized property, and the table value.
        /// No object ids, so it can sit in a report that must repeat exactly.
        /// </summary>
        public static string Describe(UdonSharpBehaviour proxy, string field)
        {
            string memory = "n/a";
            FieldInfo info = proxy.GetType().GetField(field, AnyInstance);
            if (info != null) memory = UdonValueText.Describe(true, info.GetValue(proxy));

            string serialized = "n/a";
            SerializedProperty property = new SerializedObject(proxy).FindProperty(field);
            if (property != null && property.propertyType == SerializedPropertyType.Boolean)
            {
                serialized = property.boolValue.ToString();
            }

            object tableValue;
            bool inTable = TryRead(proxy, field, out tableValue);
            return "proxyField=" + memory + " serialized=" + serialized
                + " table=" + UdonValueText.Describe(inTable, tableValue);
        }

        /// <summary>
        /// Checks that the table holds <paramref name="want"/> for a bool field and appends one
        /// diagnostic line (the three values and the verdict) to <paramref name="lines"/>.
        /// </summary>
        public static bool CheckBool(UdonSharpBehaviour proxy, string field, bool want, string where,
            List<string> lines)
        {
            object value;
            bool found = TryRead(proxy, field, out value);
            bool ok = UdonValueText.IsBool(found, value, want);
            lines.Add("diag " + field + " " + where + ": " + Describe(proxy, field)
                + (ok ? " ok" : " MISMATCH"));
            return ok;
        }
    }
}
