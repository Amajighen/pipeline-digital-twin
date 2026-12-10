Public Class MainForm
    Inherits System.Windows.Forms.Form

    Private NotFirstShow As Boolean

    Private BannerLabel As Label
    Private BlinkTimer As System.Windows.Forms.Timer
    Private blinkOn As Boolean = True

    Private alarmPriority As Integer = 0   ' 0 none, 1 Diagnostic, 2 Low, 3 High, 4 Critical
    Private alarmActive As Integer = 0
    Private alarmUnacked As Integer = 0
    Private alarmMask As Integer = 0

    ' bit n of the mask = alarm on discrete input n (same order as the twin)
    Private ReadOnly AlarmNames() As String = {"HighPressure", "LowSuctionPressure", "PumpDeadHead",
        "ValveObstruction", "ValveTravelTimeout", "RapidPressureDrop", "RapidPressureRise", "LeakSuspected", "SisHighHighTrip", "EsdActive"}

    Private ReadOnly NormalColor As Color = Color.FromArgb(62, 66, 72)

    Private Sub SetupBanner(sender As Object, e As EventArgs) Handles MyBase.Load
        BannerLabel = New Label()
        BannerLabel.Dock = DockStyle.Fill
        BannerLabel.TextAlign = ContentAlignment.MiddleLeft
        BannerLabel.Font = New Font("Segoe UI", 16, FontStyle.Bold)
        BannerLabel.Padding = New Padding(12, 0, 0, 0)
        AlarmBanner.Controls.Add(BannerLabel)

        BlinkTimer = New System.Windows.Forms.Timer()
        BlinkTimer.Interval = 500
        AddHandler BlinkTimer.Tick, AddressOf BlinkTick
        BlinkTimer.Start()

        RefreshBanner()
    End Sub

    ' ---- data from the twin -------------------------------------------------
    Private Function TryGetInt(e As Drivers.Common.PlcComEventArgs, ByRef value As Integer) As Boolean
        If e.ErrorId = 0 AndAlso e.Values IsNot Nothing AndAlso e.Values.Count > 0 Then
            Dim d As Double
            If Double.TryParse(Convert.ToString(e.Values(0)), Globalization.NumberStyles.Any,
                               Globalization.CultureInfo.InvariantCulture, d) Then
                value = CInt(d)
                Return True
            End If
        End If
        Return False
    End Function

    Private Sub subPriority_DataChanged(sender As Object, e As Drivers.Common.PlcComEventArgs) Handles subPriority.DataChanged
        Dim v As Integer
        If TryGetInt(e, v) Then
            alarmPriority = v
            RefreshBanner()
        End If
    End Sub

    Private Sub subActive_DataChanged(sender As Object, e As Drivers.Common.PlcComEventArgs) Handles subActive.DataChanged
        Dim v As Integer
        If TryGetInt(e, v) Then
            alarmActive = v
            RefreshBanner()
        End If
    End Sub

    Private Sub subUnacked_DataChanged(sender As Object, e As Drivers.Common.PlcComEventArgs) Handles subUnacked.DataChanged
        Dim v As Integer
        If TryGetInt(e, v) Then
            alarmUnacked = v
            RefreshBanner()
        End If
    End Sub

    Private Sub subMask_DataChanged(sender As Object, e As Drivers.Common.PlcComEventArgs) Handles subMask.DataChanged
        Dim v As Integer
        If TryGetInt(e, v) Then
            alarmMask = v
            RefreshBanner()
        End If
    End Sub

    ' ---- drawing ------------------------------------------------------------
    Private Function PriorityColor(p As Integer) As Color
        Select Case p
            Case 4 : Return Color.FromArgb(168, 51, 44)    ' Critical
            Case 3 : Return Color.FromArgb(201, 116, 42)   ' High
            Case 2 : Return Color.FromArgb(196, 168, 44)   ' Low
            Case 1 : Return Color.FromArgb(79, 143, 168)   ' Diagnostic
            Case Else : Return NormalColor
        End Select
    End Function

    Private Function PriorityName(p As Integer) As String
        Select Case p
            Case 4 : Return "CRITICAL"
            Case 3 : Return "HIGH"
            Case 2 : Return "LOW"
            Case 1 : Return "DIAGNOSTIC"
            Case Else : Return "NORMAL"
        End Select
    End Function

    Private Sub RefreshBanner()
        If BannerLabel Is Nothing Then Return

        If alarmActive = 0 AndAlso alarmUnacked = 0 Then
            BannerLabel.Text = "NORMAL"
        ElseIf alarmActive = 0 Then
            BannerLabel.Text = "RETURNED TO NORMAL - press Acknowledge  (unacknowledged " & alarmUnacked & ")"
        Else
            Dim names As New List(Of String)
            For i As Integer = 0 To AlarmNames.Length - 1
                If (alarmMask And (1 << i)) <> 0 Then names.Add(AlarmNames(i))
            Next
            BannerLabel.Text = PriorityName(alarmPriority) & "   " & String.Join(", ", names.ToArray()) &
                "     Active " & alarmActive & "  Unacked " & alarmUnacked
        End If
        ApplyBannerColors()
    End Sub

    Private Sub ApplyBannerColors()
        Dim c As Color
        If alarmActive > 0 Then
            c = PriorityColor(alarmPriority)
        ElseIf alarmUnacked > 0 Then
            c = PriorityColor(2)
        Else
            c = NormalColor
        End If

        ' unacknowledged alarms flash; acknowledged ones stay solid
        If alarmUnacked > 0 AndAlso Not blinkOn Then c = NormalColor

        AlarmBanner.BackColor = c
        BannerLabel.BackColor = c
        If c = NormalColor Then
            BannerLabel.ForeColor = Color.Gainsboro
        Else
            BannerLabel.ForeColor = Color.White
        End If
    End Sub

    Private Sub BlinkTick(sender As Object, e As EventArgs)
        blinkOn = Not blinkOn
        If BannerLabel IsNot Nothing Then ApplyBannerColors()
    End Sub

    Private Sub Form_VisibleChanged(ByVal sender As Object, ByVal e As System.EventArgs) Handles Me.VisibleChanged
        If NotFirstShow Then
            AdvancedHMIDrivers.Utilities.StopComsOnHidden(components, Me)
        Else
            NotFirstShow = True
        End If
    End Sub

    Private Sub MainForm_FormClosing(sender As Object, e As FormClosingEventArgs) Handles Me.FormClosing
        Dim index As Integer
        While index < My.Application.OpenForms.Count
            If My.Application.OpenForms(index) IsNot Me Then
                My.Application.OpenForms(index).Close()
            End If
            index += 1
        End While
    End Sub

    Private Sub MainForm_Load(sender As Object, e As EventArgs) Handles MyBase.Load

    End Sub

    Private Sub LicenseNote_Click(sender As Object, e As EventArgs) Handles LicenseNote.Click

    End Sub

    Private Sub Label7_Click(sender As Object, e As EventArgs) Handles Label7.Click

    End Sub
End Class
