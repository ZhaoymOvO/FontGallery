<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class mainWindow
	Inherits System.Windows.Forms.Form

	'Form overrides dispose to clean up the component list.
	<System.Diagnostics.DebuggerNonUserCode()>
	Protected Overrides Sub Dispose(disposing As Boolean)
		Try
			If disposing AndAlso components IsNot Nothing Then
				components.Dispose()
			End If
		Finally
			MyBase.Dispose(disposing)
		End Try
	End Sub

	'Required by the Windows Form Designer
	Private components As System.ComponentModel.IContainer

	'NOTE: The following procedure is required by the Windows Form Designer
	'It can be modified using the Windows Form Designer.
	'Do not modify it using the code editor.
	<System.Diagnostics.DebuggerStepThrough()>
	Private Sub InitializeComponent()
		headerPanel = New Panel()
		searchHelp = New Button()
		searchBox = New TextBox()
		Label1 = New Label()
		SplitContainer1 = New SplitContainer()
		fontList = New FontGallery.Controls.FontListBox()
		SplitContainer2 = New SplitContainer()
		fontPreviewBox = New TextBox()
		fontAttributionsList = New FontGallery.Controls.FontAttributesView()
		headerPanel.SuspendLayout()
		CType(SplitContainer1, ComponentModel.ISupportInitialize).BeginInit()
		SplitContainer1.Panel1.SuspendLayout()
		SplitContainer1.Panel2.SuspendLayout()
		SplitContainer1.SuspendLayout()
		CType(SplitContainer2, ComponentModel.ISupportInitialize).BeginInit()
		SplitContainer2.Panel1.SuspendLayout()
		SplitContainer2.Panel2.SuspendLayout()
		SplitContainer2.SuspendLayout()
		SuspendLayout()
		' 
		' headerPanel
		' 
		headerPanel.Controls.Add(searchHelp)
		headerPanel.Controls.Add(searchBox)
		headerPanel.Controls.Add(Label1)
		headerPanel.Dock = DockStyle.Top
		headerPanel.Location = New Point(0, 0)
		headerPanel.Name = "headerPanel"
		headerPanel.Size = New Size(909, 48)
		headerPanel.TabIndex = 0
		' 
		' searchHelp
		' 
		searchHelp.Anchor = AnchorStyles.Top Or AnchorStyles.Right
		searchHelp.Location = New Point(869, 9)
		searchHelp.Name = "searchHelp"
		searchHelp.Size = New Size(32, 30)
		searchHelp.TabIndex = 2
		searchHelp.Text = "?"
		searchHelp.UseVisualStyleBackColor = True
		' 
		' searchBox
		' 
		searchBox.Anchor = AnchorStyles.Top Or AnchorStyles.Left Or AnchorStyles.Right
		searchBox.Location = New Point(128, 9)
		searchBox.Name = "searchBox"
		searchBox.Size = New Size(731, 30)
		searchBox.TabIndex = 1
		' 
		' Label1
		' 
		Label1.AutoSize = True
		Label1.Location = New Point(8, 12)
		Label1.Name = "Label1"
		Label1.Size = New Size(117, 23)
		Label1.TabIndex = 0
		Label1.Text = "search here: "
		' 
		' SplitContainer1
		' 
		SplitContainer1.Anchor = AnchorStyles.Top Or AnchorStyles.Bottom Or AnchorStyles.Left Or AnchorStyles.Right
		SplitContainer1.Location = New Point(8, 48)
		SplitContainer1.Name = "SplitContainer1"
		' 
		' SplitContainer1.Panel1
		' 
		SplitContainer1.Panel1.Controls.Add(fontList)
		' 
		' SplitContainer1.Panel2
		' 
		SplitContainer1.Panel2.Controls.Add(SplitContainer2)
		SplitContainer1.Size = New Size(893, 476)
		SplitContainer1.SplitterDistance = 245
		SplitContainer1.TabIndex = 1
		' 
		' fontList
		' 
		fontList.Dock = DockStyle.Fill
		fontList.FormattingEnabled = True
		fontList.IntegralHeight = False
		fontList.Location = New Point(0, 0)
		fontList.Name = "fontList"
		fontList.Size = New Size(245, 476)
		fontList.TabIndex = 0
		' 
		' SplitContainer2
		' 
		SplitContainer2.Dock = DockStyle.Fill
		SplitContainer2.Location = New Point(0, 0)
		SplitContainer2.Name = "SplitContainer2"
		SplitContainer2.Orientation = Orientation.Horizontal
		' 
		' SplitContainer2.Panel1
		' 
		SplitContainer2.Panel1.Controls.Add(fontPreviewBox)
		' 
		' SplitContainer2.Panel2
		' 
		SplitContainer2.Panel2.Controls.Add(fontAttributionsList)
		SplitContainer2.Size = New Size(644, 476)
		SplitContainer2.SplitterDistance = 123
		SplitContainer2.TabIndex = 0
		' 
		' fontPreviewBox
		' 
		fontPreviewBox.Dock = DockStyle.Fill
		fontPreviewBox.Font = New Font("Microsoft JhengHei UI", 16.0F)
		fontPreviewBox.Location = New Point(0, 0)
		fontPreviewBox.Multiline = True
		fontPreviewBox.Name = "fontPreviewBox"
		fontPreviewBox.Size = New Size(644, 123)
		fontPreviewBox.TabIndex = 0
		fontPreviewBox.Text = "The quick brown fox jumps over the lazy dog."
		' 
		' fontAttributionsList
		' 
		fontAttributionsList.Dock = DockStyle.Fill
		fontAttributionsList.Location = New Point(0, 0)
		fontAttributionsList.Name = "fontAttributionsList"
		fontAttributionsList.Size = New Size(644, 349)
		fontAttributionsList.TabIndex = 0
		' 
		' mainWindow
		' 
		AutoScaleDimensions = New SizeF(11F, 23F)
		AutoScaleMode = AutoScaleMode.Font
		ClientSize = New Size(909, 532)
		Controls.Add(SplitContainer1)
		Controls.Add(headerPanel)
		MinimumSize = New Size(640, 480)
		Name = "mainWindow"
		Text = "FontGallery"
		headerPanel.ResumeLayout(False)
		headerPanel.PerformLayout()
		SplitContainer1.Panel1.ResumeLayout(False)
		SplitContainer1.Panel2.ResumeLayout(False)
		CType(SplitContainer1, ComponentModel.ISupportInitialize).EndInit()
		SplitContainer1.ResumeLayout(False)
		SplitContainer2.Panel1.ResumeLayout(False)
		SplitContainer2.Panel1.PerformLayout()
		SplitContainer2.Panel2.ResumeLayout(False)
		CType(SplitContainer2, ComponentModel.ISupportInitialize).EndInit()
		SplitContainer2.ResumeLayout(False)
		ResumeLayout(False)
	End Sub

	Friend WithEvents headerPanel As Panel
	Friend WithEvents Label1 As Label
	Friend WithEvents searchHelp As Button
	Friend WithEvents searchBox As TextBox
	Friend WithEvents SplitContainer1 As SplitContainer
	Friend WithEvents fontList As FontGallery.Controls.FontListBox
	Friend WithEvents SplitContainer2 As SplitContainer
	Friend WithEvents fontPreviewBox As TextBox
	Friend WithEvents fontAttributionsList As FontGallery.Controls.FontAttributesView

End Class
