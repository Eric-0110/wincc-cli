namespace CliAnything.WinCC.Utils
{
    /// <summary>The VBA helper that runs inside the Graphics Designer (see VbaHost). Paths are filled in when the helper document is generated.</summary>
    public static class VbaSource
    {
        public const string Code = @"Option Explicit

Private Const REQ As String = ""<<REQ>>""
Private Const RESP As String = ""<<RESP>>""

Private Function Esc(ByVal s As String) As String
  s = Replace(s, ""\"", ""\\"")
  s = Replace(s, vbTab, ""\t"")
  s = Replace(s, vbCr, ""\r"")
  s = Replace(s, vbLf, ""\n"")
  Esc = s
End Function

Private Function ToS(ByVal v As Variant) As String
  If IsNull(v) Or IsEmpty(v) Then ToS = """" Else ToS = CStr(v)
End Function

Private Function Tg(ByVal v As Variant) As String
  Select Case VarType(v)
    Case vbBoolean
      If v Then Tg = ""b1"" Else Tg = ""b0""
    Case vbInteger, vbLong, vbByte
      Tg = ""i"" & CStr(v)
    Case vbSingle, vbDouble, vbCurrency
      Tg = ""d"" & Trim$(Str$(v))
    Case vbString
      Tg = ""s"" & Esc(v)
    Case vbNull, vbEmpty
      Tg = ""n""
    Case Else
      Tg = ""s"" & Esc(CStr(v))
  End Select
End Function

Private Function FindDoc(ByVal docName As String) As Object
  Dim d As Object
  For Each d In Application.Documents
    If StrComp(d.Name, docName, vbTextCompare) = 0 Then
      Set FindDoc = d
      Exit Function
    End If
  Next
End Function

Private Function GetProp(o As Object, ByVal pn As String, ByRef v As Variant) As Long
  Dim p As Object
  v = Empty
  On Error Resume Next
  Set p = Nothing
  Set p = o.Properties(pn)
  If Err.Number <> 0 Or p Is Nothing Then
    Err.Clear
    GetProp = 1
    Exit Function
  End If
  If StrComp(p.Name, pn, vbTextCompare) <> 0 Then
    Err.Clear
    GetProp = 1
    Exit Function
  End If
  v = p.value
  If Err.Number <> 0 Then
    Err.Clear
    v = Empty
    GetProp = 2
    Exit Function
  End If
  GetProp = 0
End Function

Private Function ActionsOf(o As Object) As String
  Dim e As Object, n As Long, s As String
  On Error Resume Next
  For Each e In o.Events
    n = 0
    n = e.Actions.Count
    If Err.Number <> 0 Then
      Err.Clear
      n = 0
    End If
    If n > 0 Then
      If Len(s) > 0 Then s = s & "",""
      s = s & e.EventName
      If n > 1 Then s = s & ""x"" & n
    End If
  Next
  ActionsOf = s
End Function

Private Function DynamicsOf(o As Object) As String
  Dim p As Object, st As Long, dyn As Object, s As String, tn As String, nm As String
  On Error Resume Next
  For Each p In o.Properties
    st = 0
    st = p.DynamicStateType
    If Err.Number <> 0 Then
      Err.Clear
    ElseIf st <> 0 Then
      Set dyn = Nothing
      Set dyn = p.Dynamic
      If Err.Number <> 0 Then
        Err.Clear
        Set dyn = Nothing
      End If
      If Not dyn Is Nothing Then
        nm = p.Name
        tn = TypeName(dyn)
        If InStr(tn, ""VariableTrigger"") > 0 Then
          nm = nm & ""=tag:"" & dyn.VarName
        ElseIf InStr(tn, ""DynamicDialog"") > 0 Or InStr(tn, ""ScriptInfo"") > 0 Then
          nm = nm & ""=vbs""
        End If
        If Len(s) > 0 Then s = s & "",""
        s = s & nm
      End If
    End If
  Next
  DynamicsOf = s
End Function

Private Sub DoDump(ts As Object, doc As Object, props As String, scripts As Boolean)
  Dim o As Object, ty As String, txt As String, gn As String, g As Object
  Dim noText As Object, pn() As String, np As Long, i As Long
  Dim v As Variant, rc As Long, sb As String
  Set noText = CreateObject(""Scripting.Dictionary"")
  If Len(props) > 0 Then
    pn = Split(props, "","")
    np = UBound(pn) + 1
  End If
  ts.WriteLine ""#ok""
  For Each o In doc.HMIObjects
    ty = o.Type
    txt = """"
    If ty <> ""HMIActiveXControl"" Then
      If ty = ""HMIGroup"" Or Not noText.Exists(ty) Then
        rc = GetProp(o, ""Text"", v)
        If rc = 1 Then
          If ty <> ""HMIGroup"" Then noText.Add ty, True
        ElseIf rc = 0 Then
          txt = ToS(v)
        End If
      End If
    End If
    gn = """"
    On Error Resume Next
    Set g = Nothing
    Set g = o.GroupParent
    If Err.Number = 0 Then
      If Not g Is Nothing Then gn = ToS(g.ObjectName.value)
    End If
    Err.Clear
    On Error GoTo 0
    sb = Esc(ToS(o.ObjectName.value)) & vbTab & Esc(ty) & vbTab & Tg(o.Left.value) & vbTab & Tg(o.Top.value) & vbTab & Tg(o.Width.value) & vbTab & Tg(o.Height.value) & vbTab & Tg(o.Visible.value) & vbTab & Esc(txt) & vbTab & Esc(gn)
    For i = 0 To np - 1
      rc = GetProp(o, pn(i), v)
      If rc = 0 Then sb = sb & vbTab & Tg(v) Else sb = sb & vbTab & ""n""
    Next
    If scripts Then sb = sb & vbTab & Esc(ActionsOf(o)) & vbTab & Esc(DynamicsOf(o))
    ts.WriteLine sb
  Next
  ts.WriteLine ""#end""
End Sub

Private Sub DoTexts(ts As Object, doc As Object)
  Dim o As Object, ty As String, lts As Object, lt As Object, vis As String
  ts.WriteLine ""#ok""
  For Each o In doc.HMIObjects
    ty = o.Type
    If ty <> ""HMIGroup"" Then
      On Error Resume Next
      Set lts = Nothing
      Set lts = o.LDTexts
      If Err.Number <> 0 Then
        Err.Clear
        Set lts = Nothing
      End If
      On Error GoTo 0
      If Not lts Is Nothing Then
        vis = Tg(o.Visible.value)
        For Each lt In lts
          ts.WriteLine Esc(ToS(o.ObjectName.value)) & vbTab & Esc(ty) & vbTab & Tg(lt.LanguageID) & vbTab & Esc(ToS(lt.DisplayName)) & vbTab & vis
        Next
      End If
    End If
  Next
  ts.WriteLine ""#end""
End Sub

Private Sub DoProbe(ts As Object, doc As Object)
  Dim o As Object, p As Object, st As Long, dyn As Object, seen As Object, k As String
  Set seen = CreateObject(""Scripting.Dictionary"")
  ts.WriteLine ""#ok""
  On Error Resume Next
  For Each o In doc.HMIObjects
    For Each p In o.Properties
      st = 0
      st = p.DynamicStateType
      If Err.Number <> 0 Then Err.Clear
      If st <> 0 Then
        Set dyn = Nothing
        Set dyn = p.Dynamic
        If Err.Number <> 0 Then Err.Clear
        k = CStr(st) & "" "" & TypeName(dyn)
        If Not seen.Exists(k) Then
          seen.Add k, o.ObjectName.value & ""."" & p.Name
          ts.WriteLine k & vbTab & seen(k)
        End If
      End If
    Next
  Next
  ts.WriteLine ""#end""
End Sub

Private Sub Document_Opened(CancelForwarding As Boolean)
  Dim fso As Object, ts As Object, rq As Object, ln As String, k As Long, msg As String
  Dim op As String, docName As String, props As String, scripts As Boolean, doc As Object, t0 As Double
  On Error GoTo Fail
  Set fso = CreateObject(""Scripting.FileSystemObject"")
  Set rq = fso.OpenTextFile(REQ, 1, False, -1)
  Do While Not rq.AtEndOfStream
    ln = rq.ReadLine
    k = InStr(ln, ""="")
    If k > 0 Then
      Select Case Left$(ln, k - 1)
        Case ""op"": op = Mid$(ln, k + 1)
        Case ""doc"": docName = Mid$(ln, k + 1)
        Case ""props"": props = Mid$(ln, k + 1)
        Case ""scripts"": scripts = (Mid$(ln, k + 1) = ""1"")
      End Select
    End If
  Loop
  rq.Close
  Set ts = fso.CreateTextFile(RESP, True, True)
  If op = ""ping"" Then
    ts.WriteLine ""#ok""
    ts.WriteLine ""pong""
    ts.WriteLine ""#end""
  ElseIf op = ""sleep"" Then
    t0 = Timer
    Do While Timer - t0 < CDbl(props)
      DoEvents
    Loop
    ts.WriteLine ""#ok""
    ts.WriteLine ""slept""
    ts.WriteLine ""#end""
  Else
    Set doc = FindDoc(docName)
    If doc Is Nothing Then Err.Raise 5, , ""document not open: "" & docName
    Select Case op
      Case ""dump"": DoDump ts, doc, props, scripts
      Case ""texts"": DoTexts ts, doc
      Case ""probe"": DoProbe ts, doc
      Case Else: Err.Raise 5, , ""unknown op "" & op
    End Select
  End If
  ts.Close
  Exit Sub
Fail:
  msg = ""#error "" & Err.Number & "" "" & Err.Description
  On Error Resume Next
  If fso Is Nothing Then Set fso = CreateObject(""Scripting.FileSystemObject"")
  If Not ts Is Nothing Then ts.Close
  Set ts = fso.CreateTextFile(RESP, True, True)
  ts.WriteLine msg
  ts.Close
End Sub";
    }
}
