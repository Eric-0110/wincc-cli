namespace CliAnything.WinCC.Utils
{
    /// <summary>GENERATED from src\utils\vba\helper.vba by tools\gen-vba-source.ps1 (build.ps1 runs it). The VBA helper that runs inside the Graphics Designer (see VbaHost).</summary>
    public static class VbaSource
    {
        public const string Code = @"Option Explicit

Private Const REQ As String = ""<<REQ>>""
Private Const RESP As String = ""<<RESP>>""
Private seen As Object
Private notes As String
Private results As String
Private accT As Object, accN As Object

Private Sub Acc(ByVal k As String, ByVal t0 As Double)
  If accT Is Nothing Then Exit Sub
  If accT.Exists(k) Then
    accT(k) = accT(k) + Timer - t0
    accN(k) = accN(k) + 1
  Else
    accT.Add k, Timer - t0
    accN.Add k, 1
  End If
End Sub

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

Private Function Unesc(ByVal s As String) As String
  Dim i As Long, c As String, d As String, r As String
  If InStr(s, ""\"") = 0 Then
    Unesc = s
    Exit Function
  End If
  i = 1
  Do While i <= Len(s)
    c = Mid$(s, i, 1)
    If c = ""\"" And i < Len(s) Then
      i = i + 1
      d = Mid$(s, i, 1)
      Select Case d
        Case ""t"": r = r & vbTab
        Case ""r"": r = r & vbCr
        Case ""n"": r = r & vbLf
        Case Else: r = r & d
      End Select
    Else
      r = r & c
    End If
    i = i + 1
  Loop
  Unesc = r
End Function

Private Function Untg(ByVal t As String) As Variant
  Dim v As String
  If Len(t) = 0 Then
    Untg = Empty
    Exit Function
  End If
  v = Mid$(t, 2)
  Select Case Left$(t, 1)
    Case ""n"": Untg = Empty
    Case ""b"": Untg = (v = ""1"")
    Case ""i"": Untg = CLng(v)
    Case ""d"": Untg = Val(v)
    Case Else: Untg = Unesc(v)
  End Select
End Function

Private Function Coerce(old As Variant, v As Variant) As Variant
  If IsEmpty(old) Or IsNull(old) Or IsEmpty(v) Or IsNull(v) Then
    Coerce = v
    Exit Function
  End If
  Select Case VarType(old)
    Case vbBoolean: Coerce = CBool(v)
    Case vbInteger, vbLong, vbByte: Coerce = CLng(v)
    Case vbSingle, vbDouble: Coerce = CDbl(v)
    Case vbString: Coerce = CStr(v)
    Case Else: Coerce = v
  End Select
End Function

Private Function PropOf(o As Object, ByVal pn As String) As Object
  Dim p As Object
  Set p = o.Properties(pn)
  If p Is Nothing Then Err.Raise 5, , ""no property "" & pn
  If StrComp(p.Name, pn, vbTextCompare) <> 0 Then Err.Raise 5, , ""no property "" & pn
  Set PropOf = p
End Function

Private Sub SetP(o As Object, ByVal pn As String, ByVal v As Variant)
  Dim p As Object, old As Variant
  Set p = PropOf(o, pn)
  old = Empty
  On Error Resume Next
  old = p.value
  If Err.Number <> 0 Then
    Err.Clear
    old = Empty
  End If
  On Error GoTo 0
  p.value = Coerce(old, v)
End Sub

Private Function FindEvent(o As Object, ByVal en As String) As Object
  Dim ev As Object
  For Each ev In o.Events
    If StrComp(ev.EventName, en, vbBinaryCompare) = 0 Then
      Set FindEvent = ev
      Exit Function
    End If
  Next
  Err.Raise 5, , ""no event "" & en
End Function

Private Function OpenEvent(doc As Object) As Object
  Dim ev As Object
  For Each ev In doc.Events
    If ev.EventType = <<C_EVT_OPEN>> Then
      Set OpenEvent = ev
      Exit Function
    End If
  Next
  Err.Raise 5, , ""no picture-open event""
End Function

Private Function CloseEvent(doc As Object) As Object
  Dim ev As Object
  For Each ev In doc.Events
    If ev.EventType = <<C_EVT_CLOSE>> Then
      Set CloseEvent = ev
      Exit Function
    End If
  Next
  Err.Raise 5, , ""no picture-close event""
End Function

Private Sub ClearActions(ev As Object)
  Dim i As Long
  For i = ev.Actions.Count To 1 Step -1
    ev.Actions.Item(i).Delete
  Next
End Sub

Private Sub AddConnection(ev As Object, ByVal cst As String, ByVal kind As String, ByVal dstObj As String, ByVal dstAuto As String)
  Dim a As Object
  Set a = ev.Actions.AddAction(<<C_ACT_DIRECT>>)
  a.SourceLink.Type = <<C_SRC_CONST>>
  a.SourceLink.ObjectName = cst
  If kind = ""tag"" Then
    a.DestinationLink.Type = <<C_DST_VAR>>
    a.DestinationLink.ObjectName = dstObj
  Else
    a.DestinationLink.Type = <<C_DST_PROP>>
    a.DestinationLink.ObjectName = dstObj
    a.DestinationLink.AutomationName = dstAuto
  End If
End Sub

Private Sub RemoveDyn(p As Object)
  Dim st As Long
  On Error Resume Next
  st = 0
  st = p.DynamicStateType
  If Err.Number <> 0 Then
    Err.Clear
    st = 0
  End If
  On Error GoTo 0
  If st <> 0 Then p.DeleteDynamic
End Sub

Private Sub DoVarDirect(doc As Object, f() As String)
  Dim o As Object, p As Object, st As Long, d As Object
  Set o = doc.HMIObjects.Item(f(1))
  Set p = PropOf(o, f(2))
  On Error Resume Next
  st = 0
  st = p.DynamicStateType
  If Err.Number <> 0 Then
    Err.Clear
    st = 0
  End If
  On Error GoTo 0
  If st = <<C_STATE_VARDIRECT>> Then
    If StrComp(ToS(p.Dynamic.VarName), f(3), vbBinaryCompare) = 0 Then Exit Sub   ' already bound to this tag
  End If
  If st <> 0 Then p.DeleteDynamic
  Set d = p.CreateDynamic(<<C_DYN_VARDIRECT>>, f(3))
  d.CycleType = <<C_CYC_ONCHANGE>>
End Sub

Private Sub DoDialog(doc As Object, f() As String)
  Dim o As Object, p As Object, dd As Object, n As Long, i As Long, tr As Object, col As Collection, t0 As Double, late As Boolean
  t0 = Timer
  Set o = doc.HMIObjects.Item(f(1))
  Set p = PropOf(o, f(2))
  Acc ""dlg find"", t0: t0 = Timer
  RemoveDyn p
  Acc ""dlg removedyn"", t0: t0 = Timer
  ' The dialog is built on a constant expression and gets its tag expression last: then the triggers and the compile state are
  ' read for free (with the expression in from the start each of the two reads costs a compile, about 50 ms).
  Set dd = Nothing
  On Error Resume Next
  Set dd = p.CreateDynamic(<<C_DYN_DIALOG>>, ""0"")
  If Err.Number <> 0 Then
    Err.Clear
    Set dd = Nothing
  End If
  On Error GoTo 0
  If dd Is Nothing Then
    Set dd = p.CreateDynamic(<<C_DYN_DIALOG>>, Unesc(f(3)))
    late = False
  Else
    late = True
  End If
  Acc ""dlg create"", t0: t0 = Timer
  dd.ResultType = <<C_RES_ANALOG>>
  Acc ""dlg resulttype"", t0: t0 = Timer
  dd.AnalogResultInfos.ElseCase = Untg(f(4))
  Acc ""dlg else"", t0: t0 = Timer
  n = CLng(Untg(f(5)))
  For i = 0 To n - 1
    dd.AnalogResultInfos.Add CDbl(Untg(f(6 + 2 * i))), Untg(f(7 + 2 * i))
  Next
  Acc ""dlg rows"", t0: t0 = Timer
  If late Then
    dd.SourceCode = Unesc(f(3))
    Acc ""dlg setsource"", t0: t0 = Timer
  End If
  Set col = New Collection
  For Each tr In dd.Trigger.VariableTriggers
    col.Add tr
  Next
  Acc ""dlg trig enum"", t0: t0 = Timer
  For Each tr In col
    If tr.CycleType <> <<C_CYC_ONCHANGE>> Then tr.CycleType = <<C_CYC_ONCHANGE>>
  Next
  Acc ""dlg trig set"", t0: t0 = Timer
  Dim cmp As Boolean
  cmp = dd.Compiled
  Acc ""dlg compiled"", t0
  If Not cmp Then Err.Raise 5, , f(1) & ""."" & f(2) & "": the dynamic dialog does not compile""
End Sub

Private Sub CopyLang(src As Object, dst As Object)
  Dim ls As Object, ld As Object, t As Object, u As Object
  On Error Resume Next
  Set ls = Nothing
  Set ld = Nothing
  Set ls = src.LDTexts
  Set ld = dst.LDTexts
  If Err.Number <> 0 Then
    Err.Clear
    Exit Sub
  End If
  On Error GoTo 0
  If ls Is Nothing Or ld Is Nothing Then Exit Sub
  For Each t In ls
    Set u = Nothing
    On Error Resume Next
    Set u = ld.ItemByLCID(t.LanguageID)
    If Err.Number <> 0 Then
      Err.Clear
      Set u = Nothing
    End If
    On Error GoTo 0
    If Not u Is Nothing Then
      u.DisplayName = t.DisplayName
    Else
      ld.Add t.LanguageID, t.DisplayName
    End If
  Next
End Sub

Private Sub SetLang(o As Object, ByVal txt As String)
  Dim texts As Object, t As Object, ids() As Long, vals() As String, n As Long, i As Long
  On Error Resume Next
  Set texts = Nothing
  Set texts = o.LDTexts
  If Err.Number <> 0 Then
    Err.Clear
    Exit Sub
  End If
  On Error GoTo 0
  If texts Is Nothing Then Exit Sub
  n = 0
  For Each t In texts
    n = n + 1
    ReDim Preserve ids(1 To n)
    ReDim Preserve vals(1 To n)
    ids(n) = t.LanguageID
    vals(n) = ToS(t.DisplayName)
  Next
  For i = 1 To n
    If vals(i) <> txt Then texts.ItemByLCID(ids(i)).DisplayName = txt
  Next
End Sub

Private Sub AddVbs(o As Object, ByVal en As String, ByVal body As String)
  Dim ev As Object, sc As Object
  Set ev = FindEvent(o, en)
  Set sc = ev.Actions.AddAction(<<C_ACT_VBS>>)
  sc.SourceCode = body
  If Not sc.Compiled Then Err.Raise 5, , en & "" VBS does not compile""
End Sub

Private Sub AddCyclic(o As Object, ByVal pn As String, ByVal body As String, ByVal cycle As Long)
  Dim p As Object, sc As Object, proto As String, i As Long, fn As String
  Set p = PropOf(o, pn)
  Set sc = p.CreateDynamic(<<C_DYN_VBS>>, """")
  proto = ToS(sc.Prototype)
  i = InStr(1, proto, ""Function "", vbTextCompare)
  If i = 0 Then Err.Raise 5, , ""unexpected dynamic prototype: "" & proto
  fn = Trim$(Split(Mid$(proto, i + 9), ""("")(0))
  sc.SourceCode = Replace(body, ""$RESULT"", fn)
  sc.Trigger.Type = <<C_TRIG_STD>>
  sc.Trigger.CycleType = cycle
  If Not sc.Compiled Then Err.Raise 5, , pn & "" dynamic does not compile""
End Sub

Private Function IndexOfName(doc As Object, ByVal nm As String) As Long
  Dim o As Object, i As Long
  i = 0
  For Each o In doc.HMIObjects
    If ToS(o.ObjectName.value) = nm Then
      IndexOfName = i
      Exit Function
    End If
    i = i + 1
  Next
  IndexOfName = -1
End Function

Private Sub ActivateView(doc As Object)
  Dim v As Object
  For Each v In doc.Views
    v.Activate
    Exit For
  Next
End Sub

Private Sub DoStack(doc As Object, f() As String)
  Dim below As Long, k As Long, o As Object, s As Long
  ActivateView doc
  below = IndexOfName(doc, f(1)) + 1
  For k = UBound(f) To 2 Step -1
    Set o = doc.HMIObjects.Item(f(k))
    doc.Selection.DeselectAll
    o.Selected = True
    doc.Selection.SendToBack
    If IndexOfName(doc, f(k)) <> 0 Then Err.Raise 5, , ""draw order of "" & f(k) & "" did not change""
    For s = 1 To below
      doc.Selection.ForwardOneLevel
    Next
  Next
  doc.Selection.DeselectAll
End Sub

Private Sub DoOnTop(doc As Object, ByVal prefix As String)
  Dim names As Collection, o As Object, n As String, i As Long
  Set names = New Collection
  For Each o In doc.HMIObjects
    n = ToS(o.ObjectName.value)
    If Left$(n, Len(prefix)) = prefix Then names.Add n
  Next
  If names.Count = 0 Then Exit Sub
  ActivateView doc
  For i = 1 To names.Count
    doc.Selection.DeselectAll
    Set o = doc.HMIObjects.Item(names(i))
    o.Selected = True
    doc.Selection.BringToFront
  Next
  doc.Selection.DeselectAll
End Sub
Private Sub DoRemoveInvisible(doc As Object)
  ' Runtime look in a throw-away copy: objects with Visible = False or Transparency 100 are deleted (members of groups are taken out of their groups first, innermost first)
  Dim o As Object, m As Object, n As String, parent As Object, names As Collection, g As String, v As Variant, rc As Long
  Dim removed As Long, images As Long, nm As Variant, chain As Collection, grp As Variant, vis As Boolean, tr As Long
  Set parent = CreateObject(""Scripting.Dictionary"")
  Set names = New Collection
  For Each o In doc.HMIObjects
    n = ToS(o.ObjectName.value)
    If o.Type = ""HMIGroup"" Then
      For Each m In o.GroupedHMIObjects
        parent(ToS(m.ObjectName.value)) = n
      Next
    Else
      vis = True
      rc = GetProp(o, ""Visible"", v)
      If rc = 0 Then
        If VarType(v) = vbBoolean Then vis = v
      End If
      tr = 0
      rc = GetProp(o, ""Transparency"", v)
      If rc = 0 Then
        On Error Resume Next
        tr = CLng(v)
        Err.Clear
        On Error GoTo 0
      End If
      If (Not vis) Or tr >= 100 Then names.Add n
    End If
  Next
  For Each nm In names
    n = CStr(nm)
    g = n
    Set chain = New Collection
    Do While parent.Exists(g)
      g = parent(g)
      chain.Add g
    Loop
    For Each grp In chain
      On Error Resume Next
      doc.HMIObjects.Item(CStr(grp)).GroupedHMIObjects.Remove n
      Err.Clear
      On Error GoTo 0
    Next
    On Error Resume Next
    doc.HMIObjects.Item(n).Delete
    If Err.Number = 0 Then removed = removed + 1
    Err.Clear
    On Error GoTo 0
  Next
  For Each o In doc.HMIObjects
    If o.Type = ""HMIGraphicObject"" Then images = images + 1
  Next
  results = results & ""removed"" & vbTab & CStr(removed) & vbLf & ""images"" & vbTab & CStr(images) & vbLf
End Sub

Private Function ExecOp(doc As Object, f() As String) As String
  Dim o As Object, o2 As Object, pn As Variant, v As Variant, rc As Long, k As Long
  On Error GoTo Fail
  Select Case f(0)
    Case ""docprop""
      doc.Properties(f(1)).value = Coerce(doc.Properties(f(1)).value, Untg(f(2)))
    Case ""trydocprop""
      On Error Resume Next
      doc.Properties(f(1)).value = Untg(f(2))
      Err.Clear
      On Error GoTo Fail
    Case ""add""
      Set o = doc.HMIObjects.AddHMIObject(f(2), f(1))
      SetP o, ""Left"", Untg(f(3))
      SetP o, ""Top"", Untg(f(4))
      SetP o, ""Width"", Untg(f(5))
      SetP o, ""Height"", Untg(f(6))
    Case ""rminvisible""
      DoRemoveInvisible doc
    Case ""addbare""
      Set o = doc.HMIObjects.AddHMIObject(f(2), f(1))
    Case ""group""
      doc.Selection.DeselectAll
      For k = 2 To UBound(f)
        doc.HMIObjects.Item(f(k)).Selected = True
      Next
      Set o = doc.Selection.CreateGroup
      o.ObjectName.value = f(1)
      doc.Selection.DeselectAll
    Case ""set""
      Set o = doc.HMIObjects.Item(f(1))
      SetP o, f(2), Untg(f(3))
    Case ""tryset""
      On Error Resume Next
      Set o = doc.HMIObjects.Item(f(1))
      SetP o, f(2), Untg(f(3))
      Err.Clear
      On Error GoTo Fail
    Case ""dialog""
      DoDialog doc, f
    Case ""clearev""
      Set o = doc.HMIObjects.Item(f(1))
      ClearActions FindEvent(o, f(2))
    Case ""connect""
      Set o = doc.HMIObjects.Item(f(1))
      AddConnection FindEvent(o, f(2)), Unesc(f(3)), f(4), f(5), f(6)
    Case ""closeconnect""
      ClearActions CloseEvent(doc)
      AddConnection CloseEvent(doc), Unesc(f(1)), f(2), f(3), f(4)
    Case ""openconnect""
      AddConnection OpenEvent(doc), Unesc(f(1)), ""tag"", f(2), """"
    Case ""del""
      doc.HMIObjects.Item(f(1)).Delete
    Case ""rmdyn""
      Set o = doc.HMIObjects.Item(f(1))
      RemoveDyn PropOf(o, f(2))
    Case ""deselect""
      doc.Selection.DeselectAll
    Case ""copyprops""
      Set o = doc.HMIObjects.Item(f(1))
      Set o2 = doc.HMIObjects.Item(f(2))
      For Each pn In Split(f(3), "","")
        rc = GetProp(o, CStr(pn), v)
        If rc = 0 Then
          On Error Resume Next
          SetP o2, CStr(pn), v
          Err.Clear
          On Error GoTo Fail
        End If
      Next
    Case ""copylang""
      CopyLang doc.HMIObjects.Item(f(1)), doc.HMIObjects.Item(f(2))
    Case ""setlang""
      SetLang doc.HMIObjects.Item(f(1)), Unesc(f(2))
    Case ""vardirect""
      DoVarDirect doc, f
    Case ""toback""
      ActivateView doc
      doc.Selection.DeselectAll
      doc.HMIObjects.Item(f(1)).Selected = True
      doc.Selection.SendToBack
      doc.Selection.DeselectAll
    Case ""trygrpadd""
      On Error Resume Next
      doc.HMIObjects.Item(f(1)).GroupedHMIObjects.Add f(2)
      If Err.Number <> 0 Then
        notes = notes & f(2) & "" left outside group "" & f(1) & "": "" & Err.Description & vbLf
        Err.Clear
      End If
      On Error GoTo Fail
    Case ""setld""
      doc.HMIObjects.Item(f(1)).LDTexts.ItemByLCID(CLng(Untg(f(2)))).DisplayName = Unesc(f(3))
    Case ""vbs""
      Set o = doc.HMIObjects.Item(f(1))
      AddVbs o, f(2), Unesc(f(3))
    Case ""cyclic""
      Set o = doc.HMIObjects.Item(f(1))
      AddCyclic o, f(2), Unesc(f(4)), CLng(Untg(f(3)))
    Case ""stack""
      DoStack doc, f
    Case ""ontop""
      DoOnTop doc, f(1)
    Case ""grpadd""
      Set o = doc.HMIObjects.Item(f(1))
      o.GroupedHMIObjects.Add f(2)
    Case Else
      Err.Raise 5, , ""unknown op "" & f(0)
  End Select
  ExecOp = """"
  Exit Function
Fail:
  ExecOp = Err.Number & "" "" & Err.Description
End Function

Private Sub DoApply(ts As Object, doc As Object, ops As Collection)
  Dim i As Long, f() As String, m As String, nm As String, t0 As Double, tm As Object, cn As Object, k As Variant
  ActivateView doc
  Set tm = CreateObject(""Scripting.Dictionary"")
  Set cn = CreateObject(""Scripting.Dictionary"")
  notes = """"
  results = """"
  Set accT = CreateObject(""Scripting.Dictionary"")
  Set accN = CreateObject(""Scripting.Dictionary"")
  For i = 1 To ops.Count
    f = Split(ops(i), vbTab)
    t0 = Timer
    m = ExecOp(doc, f)
    If tm.Exists(f(0)) Then
      tm(f(0)) = tm(f(0)) + Timer - t0
      cn(f(0)) = cn(f(0)) + 1
    Else
      tm.Add f(0), Timer - t0
      cn.Add f(0), 1
    End If
    If Len(m) > 0 Then
      nm = """"
      If UBound(f) >= 1 Then nm = f(1)
      ts.WriteLine ""#error op "" & i & "" ("" & f(0) & "" "" & Esc(nm) & ""): "" & m
      Exit Sub
    End If
  Next
  ts.WriteLine ""#ok""
  For Each k In tm.Keys
    ts.WriteLine ""T"" & vbTab & k & vbTab & cn(k) & vbTab & Format$(tm(k) * 1000, ""0"")
  Next
  For Each k In accT.Keys
    ts.WriteLine ""T"" & vbTab & k & vbTab & accN(k) & vbTab & Format$(accT(k) * 1000, ""0"")
  Next
  For Each k In Split(notes, vbLf)
    If Len(k) > 0 Then ts.WriteLine ""N"" & vbTab & Esc(CStr(k))
  Next
  For Each k In Split(results, vbLf)
    If Len(k) > 0 Then ts.WriteLine ""K"" & vbTab & CStr(k)
  Next
  ts.WriteLine ""done "" & ops.Count
  ts.WriteLine ""#end""
End Sub

Private Sub DynInfo(ts As Object, ByVal nm As String, o As Object, ByVal pn As String)
  Dim p As Object, st As Long, dd As Object, n As Long, k As Long, cyc As String, tr As Object, inf As Object, hd As String
  hd = ""D"" & vbTab & Esc(nm) & vbTab & Esc(pn) & vbTab
  On Error Resume Next
  Set p = Nothing
  Set p = o.Properties(pn)
  If Err.Number <> 0 Or p Is Nothing Then
    Err.Clear
    ts.WriteLine hd & ""i-1""
    Exit Sub
  End If
  st = 0
  st = p.DynamicStateType
  If Err.Number <> 0 Then
    Err.Clear
    st = 0
  End If
  If st = <<C_STATE_SCRIPT>> Then
    ts.WriteLine hd & ""i"" & CStr(st)
    Set dd = Nothing
    Set dd = p.Dynamic
    If Err.Number = 0 And Not dd Is Nothing Then
      ts.WriteLine ""V"" & vbTab & Esc(nm) & vbTab & Esc(pn) & vbTab & Tg(dd.Compiled) & vbTab & Esc(ToS(dd.Prototype)) & vbTab & Tg(dd.Trigger.Type) & vbTab & Tg(dd.Trigger.CycleType) & vbTab & Esc(ToS(dd.SourceCode))
    End If
    Err.Clear
    Exit Sub
  End If
  If st = <<C_STATE_VARDIRECT>> Then
    ts.WriteLine hd & ""i"" & CStr(st)
    Set dd = Nothing
    Set dd = p.Dynamic
    If Err.Number = 0 And Not dd Is Nothing Then ts.WriteLine ""W"" & vbTab & Esc(nm) & vbTab & Esc(pn) & vbTab & Esc(ToS(dd.VarName)) & vbTab & Tg(dd.CycleType)
    Err.Clear
    Exit Sub
  End If
  If st <> <<C_STATE_DIALOG>> Then
    ts.WriteLine hd & ""i"" & CStr(st)
    Exit Sub
  End If
  Set dd = Nothing
  Set dd = p.Dynamic
  If Err.Number <> 0 Or dd Is Nothing Then
    Err.Clear
    ts.WriteLine hd & ""i-2""
    Exit Sub
  End If
  On Error GoTo 0
  Dim sc As String, cm As String, cached() As String
  sc = ToS(dd.SourceCode)
  cyc = """"
  cm = """"
  If Not seen Is Nothing Then
    If seen.Exists(sc) Then
      cached = Split(seen(sc), ""|"")
      cm = cached(0)
      cyc = cached(1)
    End If
  End If
  If Len(cm) = 0 Then
    For Each tr In dd.Trigger.VariableTriggers
      If Len(cyc) > 0 Then cyc = cyc & "",""
      cyc = cyc & CStr(tr.CycleType)
    Next
    cm = Tg(dd.Compiled)
    If Not seen Is Nothing Then seen(sc) = cm & ""|"" & cyc
  End If
  n = dd.AnalogResultInfos.Count
  ts.WriteLine hd & ""i"" & CStr(st) & vbTab & Esc(sc) & vbTab & cm & vbTab & cyc & vbTab & Tg(n) & vbTab & Tg(dd.AnalogResultInfos.ElseCase)
  For k = 1 To n
    Set inf = dd.AnalogResultInfos.Item(k)
    ts.WriteLine ""R"" & vbTab & Esc(nm) & vbTab & Esc(pn) & vbTab & Tg(inf.RangeTo) & vbTab & Tg(inf.value)
  Next
End Sub

Private Sub EventInfo(ts As Object, ByVal nm As String, ev As Object, ByVal en As String)
  Dim n As Long, k As Long, a As Object, tn As String, ln As String
  n = ev.Actions.Count
  ts.WriteLine ""E"" & vbTab & Esc(nm) & vbTab & Esc(en) & vbTab & Tg(n)
  For k = 1 To n
    Set a = ev.Actions.Item(k)
    tn = TypeName(a)
    ln = ""A"" & vbTab & Esc(nm) & vbTab & Esc(en) & vbTab & Tg(k) & vbTab & Esc(tn)
    If InStr(tn, ""DirectConnection"") > 0 Then
      ln = ln & vbTab & Tg(a.SourceLink.Type) & vbTab & Esc(ToS(a.SourceLink.ObjectName)) & vbTab & Esc(ToS(a.SourceLink.AutomationName))
      ln = ln & vbTab & Tg(a.DestinationLink.Type) & vbTab & Esc(ToS(a.DestinationLink.ObjectName)) & vbTab & Esc(ToS(a.DestinationLink.AutomationName))
    End If
    If InStr(tn, ""ScriptInfo"") > 0 Then
      On Error Resume Next
      ln = ln & vbTab & Tg(a.Compiled) & vbTab & Esc(ToS(a.SourceCode))
      Err.Clear
      On Error GoTo 0
    End If
    ts.WriteLine ln
  Next
End Sub

Private Sub DoSnap(ts As Object, doc As Object, ops As Collection)
  Dim i As Long, f() As String, o As Object, nm As String, ln As String, rc As Long, v As Variant
  Dim pn As Variant, dp As Variant, en As Variant, z As String, c As Long, mark As String, cev As Object
  ts.WriteLine ""#ok""
  Set seen = CreateObject(""Scripting.Dictionary"")
  ts.WriteLine ""S"" & vbTab & Tg(doc.Properties(""Width"").value) & vbTab & Tg(doc.Properties(""Height"").value) & vbTab & Tg(doc.HMIObjects.Count)
  z = """"
  c = 0
  For Each o In doc.HMIObjects
    z = z & vbTab & Esc(ToS(o.ObjectName.value))
    c = c + 1
    If c Mod 100 = 0 Then
      ts.WriteLine ""Z"" & z
      z = """"
    End If
  Next
  If Len(z) > 0 Then ts.WriteLine ""Z"" & z
  EventInfo ts, ""*doc*"", OpenEvent(doc), ""OPEN""
  Set cev = Nothing
  On Error Resume Next
  Set cev = CloseEvent(doc)
  If Err.Number <> 0 Then
    Err.Clear
    Set cev = Nothing
  End If
  On Error GoTo 0
  If Not cev Is Nothing Then EventInfo ts, ""*close*"", cev, ToS(cev.EventName)
  For i = 1 To ops.Count
    f = Split(ops(i), vbTab)
    If f(0) = ""mark"" Then mark = f(1)
    If f(0) = ""deep"" Then Set seen = Nothing
    If f(0) = ""obj"" Then
      nm = f(1)
      Set o = Nothing
      On Error Resume Next
      Set o = doc.HMIObjects.Item(nm)
      If Err.Number <> 0 Then
        Err.Clear
        Set o = Nothing
      End If
      On Error GoTo 0
      If o Is Nothing Then
        ts.WriteLine ""O"" & vbTab & Esc(nm) & vbTab & ""b0""
      Else
        ln = ""O"" & vbTab & Esc(nm) & vbTab & ""b1"" & vbTab & Esc(o.Type)
        For Each pn In Array(""Left"", ""Top"", ""Width"", ""Height"", ""Visible"", ""Transparency"", ""GraphicList"", ""PictureName"", ""Text"", ""PicReferenced"", ""UserData"", ""BoxType"", ""EditAtOnce"", ""FillStyle"", ""BackColor"", ""Layer"", ""OnTop"", ""IndependentWindow"")
          rc = GetProp(o, CStr(pn), v)
          If rc = 0 Then ln = ln & vbTab & Tg(v) Else ln = ln & vbTab & ""n""
        Next
        ts.WriteLine ln
        If Len(f(2)) > 0 Then
          For Each dp In Split(f(2), "","")
            DynInfo ts, nm, o, CStr(dp)
          Next
        End If
        If Len(f(3)) > 0 Then
          For Each en In Split(f(3), "","")
            EventInfo ts, nm, FindEvent(o, CStr(en)), CStr(en)
          Next
        End If
      End If
    End If
  Next
  If Len(mark) > 0 Then
    For Each o In doc.HMIObjects
      rc = GetProp(o, ""UserData"", v)
      If rc = 0 Then
        If InStr(ToS(v), mark) > 0 Then
          nm = ToS(o.ObjectName.value)
          rc = GetProp(o, ""Visible"", v)
          ts.WriteLine ""U"" & vbTab & Esc(nm) & vbTab & Tg(v)
        End If
      End If
    Next
  End If
  ts.WriteLine ""#end""
End Sub

Private Sub Document_Opened(CancelForwarding As Boolean)
  Dim fso As Object, ts As Object, rq As Object, ln As String, k As Long, msg As String, ops As Collection
  Dim op As String, docName As String, props As String, scripts As Boolean, doc As Object, t0 As Double
  On Error GoTo Fail
  Set ops = New Collection
  Set fso = CreateObject(""Scripting.FileSystemObject"")
  Set rq = fso.OpenTextFile(REQ, 1, False, -1)
  Do While Not rq.AtEndOfStream
    ln = rq.ReadLine
    If Left$(ln, 1) = ""@"" Then
      ops.Add Mid$(ln, 2)
    Else
      k = InStr(ln, ""="")
      If k > 0 Then
        Select Case Left$(ln, k - 1)
          Case ""op"": op = Mid$(ln, k + 1)
          Case ""doc"": docName = Mid$(ln, k + 1)
          Case ""props"": props = Mid$(ln, k + 1)
          Case ""scripts"": scripts = (Mid$(ln, k + 1) = ""1"")
        End Select
      End If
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
      Case ""snap"": DoSnap ts, doc, ops
      Case ""apply"": DoApply ts, doc, ops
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
