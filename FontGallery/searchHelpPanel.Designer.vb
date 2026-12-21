<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()> _
Partial Class searchHelpPanel
	Inherits System.Windows.Forms.Form

	'Form overrides dispose to clean up the component list.
	<System.Diagnostics.DebuggerNonUserCode()> _
	Protected Overrides Sub Dispose(ByVal disposing As Boolean)
		Try
			If disposing AndAlso components IsNot Nothing Then
				components.Dispose()
			End If
		Finally
			MyBase.Dispose(disposing)
		End Try
	End Sub

	'Required by the Windows Form Designer.
	Private components As System.ComponentModel.IContainer

	'NOTE: The following procedure is required by the Windows Form Designer.
	'It can be modified using the Windows Form Designer.
	'Do not modify it using the code editor.
	<System.Diagnostics.DebuggerStepThrough()> _
	Private Sub InitializeComponent()
		SuspendLayout()
		' 
		' searchHelpPanel
		' 
		AutoScaleDimensions = New SizeF(11F, 23F)
		AutoScaleMode = AutoScaleMode.Font
		ClientSize = New Size(680, 520)
		FormBorderStyle = FormBorderStyle.SizableToolWindow
		MinimumSize = New Size(520, 380)
		Name = "searchHelpPanel"
		StartPosition = FormStartPosition.CenterParent
		Text = "Search Help"
		ResumeLayout(False)
	End Sub

End Class
