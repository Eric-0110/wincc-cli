using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using CliAnything.WinCC.Cli;
using Interop.HMIGenObjects;

namespace CliAnything.WinCC.Utils
{
    /// <summary>
    /// HMIGenObjects.HMIGO: Siemens' project automation interface (tags, tag logging, alarm messages, texts, languages).
    /// Works on the project open in WinCC Explorer. Pattern: Create/Get ... set properties ... Commit ... Close.
    /// </summary>
    public sealed class Hmigo : IDisposable
    {
        readonly HMIGOClass go;

        public Hmigo()
        {
            if (IntPtr.Size != 4) throw new CliException("must run as a 32-bit process");
            Backend.RequireExplorer();
            go = new HMIGOClass();
        }

        public void Dispose() { try { Marshal.FinalReleaseComObject(go); } catch (Exception) { } }

        static CliException Fail(string what, Exception ex)
        {
            string m = Aso.Wrap(what, ex).Message;
            if (m.Contains("0x80046416")) m += " (the project is activated: run 'runtime stop' first)";
            return new CliException(m);
        }

        // ---------------------------------------------------------------- tags
        public static readonly Dictionary<string, HMIGO_TAG_TYPE> TagTypes = new Dictionary<string, HMIGO_TAG_TYPE>(StringComparer.OrdinalIgnoreCase)
        {
            { "bool", HMIGO_TAG_TYPE.TAG_BINARY_TAG }, { "int8", HMIGO_TAG_TYPE.TAG_SIGNED_8BIT_VALUE }, { "uint8", HMIGO_TAG_TYPE.TAG_UNSIGNED_8BIT_VALUE },
            { "int16", HMIGO_TAG_TYPE.TAG_SIGNED_16BIT_VALUE }, { "uint16", HMIGO_TAG_TYPE.TAG_UNSIGNED_16BIT_VALUE },
            { "int32", HMIGO_TAG_TYPE.TAG_SIGNED_32BIT_VALUE }, { "uint32", HMIGO_TAG_TYPE.TAG_UNSIGNED_32BIT_VALUE },
            { "float", HMIGO_TAG_TYPE.TAG_FLOATINGPOINT_NUMBER_32BIT_IEEE_754 }, { "double", HMIGO_TAG_TYPE.TAG_FLOATINGPOINT_NUMBER_64BIT_IEEE_754 },
            { "text8", HMIGO_TAG_TYPE.TAG_TEXT_TAG_8BIT_CHARACTER_SET }, { "text16", HMIGO_TAG_TYPE.TAG_TEXT_TAG_16BIT_CHARACTER_SET },
            { "int64", HMIGO_TAG_TYPE.TAG_SIGNED_64BIT_VALUE }, { "uint64", HMIGO_TAG_TYPE.TAG_UNSIGNED_64BIT_VALUE }, { "datetime", HMIGO_TAG_TYPE.TAG_DATE_TIME },
        };

        public static HMIGO_TAG_TYPE ParseTagType(string s)
        {
            HMIGO_TAG_TYPE t;
            if (!TagTypes.TryGetValue(s ?? "", out t)) throw new CliException("unknown tag type '" + s + "' (" + string.Join(", ", TagTypes.Keys) + ")");
            return t;
        }

        public void TagCreate(string name, HMIGO_TAG_TYPE type, string group, string min, string max, string start, string comment, string connection, string address)
        {
            try
            {
                go.CreateTag(name, type, connection ?? "", address ?? "", group ?? "");
                if (min != null) go.TagMinimum = min;
                if (max != null) go.TagMaximum = max;
                if (start != null) go.TagStart = start;
                if (comment != null) go.TagComment = comment;
                go.CommitTag();
            }
            catch (COMException ex) { throw Fail("create tag " + name, ex); }
            finally { try { go.CloseTag(); } catch (COMException) { } }
        }

        public Dictionary<string, object> TagGet(string name)
        {
            try
            {
                go.GetTag(name);
                var d = new Dictionary<string, object> { { "name", go.TagName }, { "type", go.TagType.ToString() }, { "min", go.TagMinimum }, { "max", go.TagMaximum }, { "start", go.TagStart }, { "comment", go.TagComment } };
                return d;
            }
            catch (COMException ex) { throw Fail("read tag " + name, ex); }
            finally { try { go.CloseTag(); } catch (COMException) { } }
        }

        public void TagDelete(string name)
        {
            try { go.DeleteTag(name); } catch (COMException ex) { throw Fail("delete tag " + name, ex); }
        }

        // ---------------------------------------------------------------- texts / languages
        public int TextCreate(int language, string text)
        {
            int id;
            try { go.CreateText(language, text, HMIGO_TEXT_CREATE_MODE.TEXT_CREATE_ALWAYS, out id); }
            catch (COMException ex) { throw Fail("create text", ex); }
            return id;
        }
        public void TextModify(int language, int id, string text)
        {
            try { go.ModifyText(language, id, text); } catch (COMException ex) { throw Fail("modify text " + id, ex); }
        }
        public void TextDelete(int id)
        {
            try { go.DeleteText(id); } catch (COMException ex) { throw Fail("delete text " + id, ex); }
        }

        // ---------------------------------------------------------------- alarm messages
        public void AlarmCreate(int number, int classId, int typeId, int textId, string tag, int bit)
        {
            try
            {
                object tagArg = string.IsNullOrEmpty(tag) ? (object)System.Reflection.Missing.Value : tag;
                go.CreateSingleAlarm(number, (HMIGO_SINGLE_ALARM_CLASS_ID)classId, typeId, textId, tagArg, bit);
                go.CommitSingleAlarm();
            }
            catch (COMException ex) { throw Fail("create message " + number, ex); }
            finally { try { go.CloseSingleAlarm(); } catch (COMException) { } }
        }
        public void AlarmDelete(int number)
        {
            try { go.DeleteSingleAlarm(number); } catch (COMException ex) { throw Fail("delete message " + number, ex); }
        }

        // ---------------------------------------------------------------- tag logging
        public void ArchiveCreate(string name, bool compress, int? bufferSize, bool? disk)
        {
            try
            {
                go.CreateTlgArchive(name, compress ? HMIGO_TLG_ARCHIVE_TYPE.TLG_COMPRESSARCHIVE : HMIGO_TLG_ARCHIVE_TYPE.TLG_PROCESSARCHIVE);
                if (bufferSize.HasValue) go.TlgArchiveBufferSize = bufferSize.Value;
                if (disk.HasValue) go.TlgArchiveBufferType = disk.Value ? HMIGO_TLG_ARCHIVE_BUFFER_TYPE.TLG_BUFFER_TYPE_DISK : HMIGO_TLG_ARCHIVE_BUFFER_TYPE.TLG_BUFFER_TYPE_RAM;
                go.CommitTlgArchive();
            }
            catch (COMException ex) { throw Fail("create archive " + name, ex); }
            finally { try { go.CloseTlgArchive(); } catch (COMException) { } }
        }
        public void ArchiveDelete(string name)
        {
            try { go.DeleteTlgArchive(name); } catch (COMException ex) { throw Fail("delete archive " + name, ex); }
        }

        public static readonly Dictionary<string, HMIGO_TLG_TRIGGER_BASE> TriggerBases = new Dictionary<string, HMIGO_TLG_TRIGGER_BASE>(StringComparer.OrdinalIgnoreCase)
        {
            { "500ms", HMIGO_TLG_TRIGGER_BASE.TLG_TRIGGER_BASE_500MS }, { "sec", HMIGO_TLG_TRIGGER_BASE.TLG_TRIGGER_BASE_SEC }, { "min", HMIGO_TLG_TRIGGER_BASE.TLG_TRIGGER_BASE_MIN },
            { "hour", HMIGO_TLG_TRIGGER_BASE.TLG_TRIGGER_BASE_HOUR }, { "day", HMIGO_TLG_TRIGGER_BASE.TLG_TRIGGER_BASE_DAY },
        };
        public void TriggerCreate(string name, string baseName, int factor)
        {
            HMIGO_TLG_TRIGGER_BASE b;
            if (!TriggerBases.TryGetValue(baseName ?? "", out b)) throw new CliException("trigger base '" + baseName + "' (" + string.Join(", ", TriggerBases.Keys) + ")");
            try { go.CreateTlgTrigger(name, b, factor); go.CommitTlgTrigger(); }
            catch (COMException ex) { throw Fail("create trigger " + name, ex); }
            finally { try { go.CloseTlgTrigger(); } catch (COMException) { } }
        }
        public void TriggerDelete(string name)
        {
            try { go.DeleteTlgTrigger(name); } catch (COMException ex) { throw Fail("delete trigger " + name, ex); }
        }

        public static readonly Dictionary<string, HMIGO_TLG_TAG_ARCHIVING> ArchiveModes = new Dictionary<string, HMIGO_TLG_TAG_ARCHIVING>(StringComparer.OrdinalIgnoreCase)
        {
            { "cyclic", HMIGO_TLG_TAG_ARCHIVING.TLG_TAG_CYCLIC_CONTINUOUS }, { "selective", HMIGO_TLG_TAG_ARCHIVING.TLG_TAG_CYCLIC_SELECTIVE },
            { "change", HMIGO_TLG_TAG_ARCHIVING.TLG_TAG_ON_EVERY_CHANGE }, { "acyclic", HMIGO_TLG_TAG_ARCHIVING.TLG_TAG_ACYCLIC }, { "demand", HMIGO_TLG_TAG_ARCHIVING.TLG_TAG_ON_DEMAND },
        };
        public void ArchiveTagCreate(string archive, string tag, bool binary, string mode, string trigger)
        {
            HMIGO_TLG_TAG_ARCHIVING m;
            if (!ArchiveModes.TryGetValue(mode ?? "cyclic", out m)) throw new CliException("archive mode '" + mode + "' (" + string.Join(", ", ArchiveModes.Keys) + ")");
            try
            {
                go.CreateTlgTag(archive, tag, binary ? HMIGO_TLG_TAG_TYPE.TLG_TAG_TYPE_BINARY : HMIGO_TLG_TAG_TYPE.TLG_TAG_TYPE_ANALOG);
                go.TlgTagArchiving = m;
                if (!string.IsNullOrEmpty(trigger)) { go.TlgTagTriggerArchiving = trigger; go.TlgTagTriggerScan = trigger; }
                go.TlgTagNameProcTag = tag;
                go.CommitTlgTag();
            }
            catch (COMException ex) { throw Fail("create archive tag " + archive + "/" + tag, ex); }
            finally { try { go.CloseTlgTag(); } catch (COMException) { } }
        }
        public void ArchiveTagDelete(string archive, string tag)
        {
            try { go.DeleteTlgTag(archive, tag); } catch (COMException ex) { throw Fail("delete archive tag " + archive + "/" + tag, ex); }
        }
    }
}