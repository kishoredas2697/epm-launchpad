Attribute VB_Name = "LaunchpadBridge"
'==============================================================================
' EPM Launchpad - Excel bridge
' Called from the EPM Launchpad desktop app through Application.Run.
' Wraps the Oracle Smart View VBA API (HsAddin) so the app can connect a sheet,
' lay down a template grid, apply a POV and retrieve, in one call.
'
' Credentials are passed in memory for each call. Nothing is stored here.
'==============================================================================
Option Explicit

Private Declare PtrSafe Function HypConnect Lib "HsAddin" (ByVal vtSheetName As Variant, ByVal vtUserName As Variant, ByVal vtPassword As Variant, ByVal vtFriendlyName As Variant) As Long
Private Declare PtrSafe Function HypConnectionExists Lib "HsAddin" (ByVal vtFriendlyName As Variant) As Variant
Private Declare PtrSafe Function HypCreateConnectionEx Lib "HsAddin" (ByVal vtProviderType As Variant, ByVal vtServerName As Variant, ByVal vtApplicationName As Variant, ByVal vtDatabaseName As Variant, ByVal vtFormName As Variant, ByVal vtProviderURL As Variant, ByVal vtFriendlyName As Variant, ByVal vtUserName As Variant, ByVal vtPassword As Variant, ByVal vtDescription As Variant, ByVal vtReserved1 As Variant, ByVal vtReserved2 As Variant) As Long
Private Declare PtrSafe Function HypRetrieve Lib "HsAddin" (ByVal vtSheetName As Variant) As Long
Private Declare PtrSafe Function HypSetPOV Lib "HsAddin" (ByVal vtSheetName As Variant, ParamArray MemberList() As Variant) As Long

Public Const LP_BRIDGE_VERSION As String = "1.4.0"

' Result of the last basic-auth call, reported back to the app.
Private mLastAuthRc As Long

' Health check used by the app.
Public Function LP_Ping() As String
    LP_Ping = "pong|" & LP_BRIDGE_VERSION
End Function

' Connects the sheet, writes the optional template grid, retrieves, applies the optional POV.
' Returns "OK", "WARN|step|detail" or "ERR|step|detail".
'   serverCandidates : ";"-separated server names to try in the URL|server|app|db connection string
'   gridTsv          : rows separated by LF, cells separated by TAB. Empty = Smart View default grid
'   povList          : "Dim#Member;Dim#Member". Empty = keep the cube default POV
Public Function LP_Launch(ByVal sheetName As String, ByVal svUrl As String, ByVal serverCandidates As String, _
                          ByVal appName As String, ByVal cubeName As String, ByVal userName As String, _
                          ByVal userPwd As String, ByVal friendlyName As String, ByVal gridTsv As String, _
                          ByVal povList As String) As String
    Dim stepName As String
    Dim rc As Long
    Dim ws As Worksheet

    On Error GoTo Fail

    stepName = "sheet"
    Set ws = ActiveWorkbook.Worksheets(sheetName)
    ws.Activate

    stepName = "connect"
    rc = LP_ConnectSheet(sheetName, svUrl, serverCandidates, appName, cubeName, userName, userPwd, friendlyName)
    If rc <> 0 Then
        LP_Launch = "ERR|connect|" & rc & " (basic auth " & mLastAuthRc & ")"
        Exit Function
    End If

    If Len(gridTsv) > 0 Then
        stepName = "template"
        LP_WriteGrid ws, gridTsv
    End If

    stepName = "retrieve"
    rc = HypRetrieve(sheetName)
    LP_Log "HypRetrieve: rc=" & rc
    If rc <> 0 Then
        LP_Launch = "ERR|retrieve|" & rc
        Exit Function
    End If

    If Len(povList) > 0 Then
        stepName = "pov"
        rc = LP_ApplyPov(sheetName, povList)
        If rc = 0 Then rc = HypRetrieve(sheetName)
        If rc <> 0 Then
            LP_Launch = "WARN|pov|" & rc
            Exit Function
        End If
    End If

    ws.Range("A1").Select
    LP_Launch = "OK|auth=" & mLastAuthRc
    Exit Function

Fail:
    LP_Launch = "ERR|" & stepName & "|" & Err.Number & " " & Err.Description
End Function

' Refreshes the active sheet.
Public Function LP_Retrieve() As String
    Dim rc As Long
    On Error GoTo Fail
    rc = HypRetrieve(Empty)
    If rc = 0 Then LP_Retrieve = "OK" Else LP_Retrieve = "ERR|retrieve|" & rc
    Exit Function
Fail:
    LP_Retrieve = "ERR|retrieve|" & Err.Number & " " & Err.Description
End Function

'------------------------------------------------------------------------------
' Internals
'------------------------------------------------------------------------------

Private Function LP_ConnectSheet(ByVal sheetName As String, ByVal svUrl As String, ByVal serverCandidates As String, _
                                 ByVal appName As String, ByVal cubeName As String, ByVal userName As String, _
                                 ByVal userPwd As String, ByVal friendlyName As String) As Long
    Dim rc As Long
    Dim parts() As String
    Dim i As Long
    Dim srv As String
    Dim firstSrv As String
    Dim conn As String

    rc = -1
    LP_Log "---- launch " & appName & "." & cubeName & " as " & userName & " on " & svUrl

    ' Sign-in: if Smart View needs it, it opens Oracle's Login window and the EPM Launchpad app fills it in.
    ' (HypSetBasicAuthToken was removed: on EPM Cloud it did not skip the page and could crash when a session already existed.)
    mLastAuthRc = 0

    parts = Split(serverCandidates, ";")
    firstSrv = Trim$(parts(LBound(parts)))

    ' 1) Named private connection (created once). Smart View handles a second sheet on the same
    '    connection more reliably this way than with a URL|server|app|db string.
    If Len(friendlyName) > 0 Then
        If Not CBool(HypConnectionExists(friendlyName)) Then
            rc = HypCreateConnectionEx("Planning", firstSrv, appName, cubeName, "", svUrl, friendlyName, userName, userPwd, "Created by EPM Launchpad", "", "")
            LP_Log "HypCreateConnectionEx(" & friendlyName & "): rc=" & rc
        End If
        LP_Log "HypConnect(" & friendlyName & "): calling"
        rc = HypConnect(sheetName, userName, userPwd, friendlyName)
        LP_Log "HypConnect(" & friendlyName & "): rc=" & rc
        If rc = 0 Then LP_ConnectSheet = 0: Exit Function
    End If

    ' 2) Connection string URL|server|app|db, trying each server name.
    For i = LBound(parts) To UBound(parts)
        srv = Trim$(parts(i))
        If Len(srv) > 0 Then
            conn = svUrl & "|" & srv & "|" & appName & "|" & cubeName
            LP_Log "HypConnect(" & conn & "): calling"
            rc = HypConnect(sheetName, userName, userPwd, conn)
            LP_Log "HypConnect: rc=" & rc
            If rc = 0 Then LP_ConnectSheet = 0: Exit Function
        End If
    Next i

    LP_ConnectSheet = rc
End Function

' Appends a line to %APPDATA%\EPMLaunchpad\logs\bridge.log. Never logs passwords.
Private Sub LP_Log(ByVal msg As String)
    Dim f As Integer
    On Error Resume Next
    f = FreeFile
    Open Environ$("APPDATA") & "\EPMLaunchpad\logs\bridge.log" For Append As #f
    Print #f, Format$(Now, "yyyy-mm-dd hh:nn:ss") & "  " & msg
    Close #f
End Sub

Private Sub LP_WriteGrid(ByVal ws As Worksheet, ByVal gridTsv As String)
    Dim rowArr() As String
    Dim cellArr() As String
    Dim r As Long, c As Long
    Dim v As String

    ws.Cells.Clear
    gridTsv = Replace(gridTsv, vbCr, "")
    rowArr = Split(gridTsv, vbLf)
    For r = LBound(rowArr) To UBound(rowArr)
        cellArr = Split(rowArr(r), vbTab)
        For c = LBound(cellArr) To UBound(cellArr)
            v = cellArr(c)
            If Len(v) > 0 Then
                ' Prefix with ' so member names like 2025 or 01 stay text.
                ws.Cells(r + 1, c + 1).Value = "'" & v
            End If
        Next c
    Next r
End Sub

Private Function LP_ApplyPov(ByVal sheetName As String, ByVal povList As String) As Long
    Dim m() As String
    Dim n As Long
    Dim i As Long
    Dim items(0 To 19) As String

    m = Split(povList, ";")
    n = 0
    For i = LBound(m) To UBound(m)
        If Len(Trim$(m(i))) > 0 And n <= 19 Then
            items(n) = Trim$(m(i))
            n = n + 1
        End If
    Next i

    ' HypSetPOV takes a ParamArray, so each count gets its own call.
    Select Case n
        Case 0: LP_ApplyPov = 0
        Case 1: LP_ApplyPov = HypSetPOV(sheetName, items(0))
        Case 2: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1))
        Case 3: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2))
        Case 4: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3))
        Case 5: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4))
        Case 6: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5))
        Case 7: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5), items(6))
        Case 8: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5), items(6), items(7))
        Case 9: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5), items(6), items(7), items(8))
        Case 10: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5), items(6), items(7), items(8), items(9))
        Case 11: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5), items(6), items(7), items(8), items(9), items(10))
        Case 12: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5), items(6), items(7), items(8), items(9), items(10), items(11))
        Case 13: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5), items(6), items(7), items(8), items(9), items(10), items(11), items(12))
        Case 14: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5), items(6), items(7), items(8), items(9), items(10), items(11), items(12), items(13))
        Case 15: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5), items(6), items(7), items(8), items(9), items(10), items(11), items(12), items(13), items(14))
        Case Else: LP_ApplyPov = HypSetPOV(sheetName, items(0), items(1), items(2), items(3), items(4), items(5), items(6), items(7), items(8), items(9), items(10), items(11), items(12), items(13), items(14), items(15))
    End Select
End Function
