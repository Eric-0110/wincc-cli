using System;
using System.Collections.Generic;
using System.Threading;
using Interop.HMIGenObjects;

class HmigoDemo {
  static string Show(object v) {
    if (v == null) return "null"; if (v is DBNull) return "DBNull"; if (v is string) return "\"" + v + "\"";
    Array a = v as Array;
    if (a != null) { var p = new List<string>(); foreach (object x in a) { if (p.Count >= 12) { p.Add("..."); break; } p.Add(Show(x)); } return "[" + string.Join(", ", p.ToArray()) + "]"; }
    return v.ToString();
  }
  static void Step(string name, Action f) {
    try { f(); Console.WriteLine("OK   " + name); }
    catch (Exception ex) { while (ex is System.Reflection.TargetInvocationException && ex.InnerException != null) ex = ex.InnerException; Console.WriteLine("FAIL " + name + "  0x" + ex.HResult.ToString("X8") + " " + ex.Message.Replace("\r", " ").Replace("\n", " ")); }
  }
  static int Main(string[] a) {
    string mode = a[0];
    var t = new Thread(() => {
      var go = new HMIGOClass();
      object arr;
      if (mode == "create") {
        Step("list groups", () => { go.ListTag(HMIGO_TAG_LIST_TYPE.TAG_GROUPS, out arr, ""); Console.WriteLine("     groups=" + Show(arr)); });
        Step("list connections", () => { go.ListTag(HMIGO_TAG_LIST_TYPE.TAG_CONNECTIONS, out arr, ""); Console.WriteLine("     connections=" + Show(arr)); });
        Step("list channels", () => { go.ListTag(HMIGO_TAG_LIST_TYPE.TAG_CHANNELS, out arr, ""); Console.WriteLine("     channels=" + Show(arr)); });
        Step("list languages", () => { go.ListText(HMIGO_TEXT_LIST_TYPE.TEXT_LANGUAGE_IDS, out arr, 0, ""); Console.WriteLine("     languages=" + Show(arr)); });
        Step("create tag GoTag1 (float32, no group)", () => { go.CreateTag("GoTag1", HMIGO_TAG_TYPE.TAG_FLOATINGPOINT_NUMBER_32BIT_IEEE_754, "", "", ""); go.TagStart = "12.5"; go.TagComment = "created by HMIGO"; go.CommitTag(); go.CloseTag(); });
        Step("create tag GoTag2 (binary, group GoGroup)", () => { go.CreateTag("GoGroup\\GoTag2", HMIGO_TAG_TYPE.TAG_BINARY_TAG, "", "", "GoGroup"); go.CommitTag(); go.CloseTag(); });
        Step("create tlg archive GoArc", () => { go.CreateTlgArchive("GoArc", HMIGO_TLG_ARCHIVE_TYPE.TLG_PROCESSARCHIVE); go.CommitTlgArchive(); go.CloseTlgArchive(); });
        Step("create tlg trigger GoTrig", () => { go.CreateTlgTrigger("GoTrig", HMIGO_TLG_TRIGGER_BASE.TLG_TRIGGER_BASE_SEC, 5); go.CommitTlgTrigger(); go.CloseTlgTrigger(); });
        Step("create tlg tag", () => { go.CreateTlgTag("GoArc", "GoTag1", HMIGO_TLG_TAG_TYPE.TLG_TAG_TYPE_ANALOG); go.TlgTagArchiving = HMIGO_TLG_TAG_ARCHIVING.TLG_TAG_CYCLIC_CONTINUOUS; go.TlgTagTriggerArchiving = "GoTrig"; go.TlgTagTriggerScan = "GoTrig"; go.TlgTagNameProcTag = "GoTag1"; go.CommitTlgTag(); go.CloseTlgTag(); });
        int tid = 0;
        Step("create text", () => { go.CreateText(2052, "HMIGO测试消息", HMIGO_TEXT_CREATE_MODE.TEXT_CREATE_ALWAYS, out tid); Console.WriteLine("     textId=" + tid); });
        Step("create single alarm 910001", () => { go.CreateSingleAlarm(910001, HMIGO_SINGLE_ALARM_CLASS_ID.SINGLE_ALARM_ERROR, 1, tid, "GoTag1", 0); go.CommitSingleAlarm(); go.CloseSingleAlarm(); });
        Step("list tlg archives", () => { go.ListTlgArchive(HMIGO_TLG_ARCHIVE_LIST_TYPE.TLG_ARCHIVE_NAMES, out arr, ""); Console.WriteLine("     archives=" + Show(arr)); });
        Step("list single alarms", () => { go.ListSingleAlarm(HMIGO_SINGLE_ALARM_LIST_TYPE.SINGLE_ALARM_MESSAGE_NUMBERS, out arr, ""); Console.WriteLine("     alarms=" + Show(arr)); });
        Step("add language 1028", () => { go.CreateTextLanguage(1028); });
      } else {
        Step("delete language 1028", () => go.DeleteTextLanguage(1028));
        Step("delete single alarm", () => go.DeleteSingleAlarm(910001));
        Step("delete tlg tag", () => go.DeleteTlgTag("GoArc", "GoTag1"));
        Step("delete tlg trigger", () => go.DeleteTlgTrigger("GoTrig"));
        Step("delete tlg archive", () => go.DeleteTlgArchive("GoArc"));
        Step("delete tag GoTag2", () => go.DeleteTag("GoGroup\\GoTag2"));
        Step("delete tag GoTag1", () => go.DeleteTag("GoTag1"));
        Step("delete texts", () => { go.ListText(HMIGO_TEXT_LIST_TYPE.TEXT_IDS, out arr, 2052, "HMIGO*"); Console.WriteLine("     text ids=" + Show(arr)); });
      }
    });
    t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(120000); return 0;
  }
}
