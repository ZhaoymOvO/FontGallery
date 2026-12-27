Option Strict On
Option Explicit On

Imports System.Drawing
Imports System.Runtime.InteropServices
Imports FontGallery.Models

Namespace Services

    ''' <summary>
    ''' Thread-safe LRU cache for GDI+ System.Drawing.Font instances used by owner-drawn controls.
    ''' Resolves unsupported FontStyle combinations via FontFamily.IsStyleAvailable and falls back
    ''' to the system UI font when a GDI family cannot be instantiated.
    ''' </summary>
    Public NotInheritable Class FontRenderCache
        Implements IDisposable

        Public Const DefaultCapacity As Integer = 100
        Public Const MaxEmSize As Single = 16384.0F

        Private Shared ReadOnly SystemUiFamilyName As String = ResolveSystemUiFamilyName()

        Private Shared ReadOnly StyleFallbackOrder As FontStyle() = {
            FontStyle.Regular,
            FontStyle.Bold,
            FontStyle.Italic,
            FontStyle.Bold Or FontStyle.Italic,
            FontStyle.Underline,
            FontStyle.Strikeout
        }

        Private ReadOnly _syncRoot As New Object()
        Private ReadOnly _capacity As Integer
        Private ReadOnly _entries As New Dictionary(Of FontCacheKey, LinkedListNode(Of CacheNode))()
        Private ReadOnly _lruOrder As New LinkedList(Of CacheNode)()
        Private _disposed As Boolean

        Public Sub New(Optional maxCapacity As Integer = DefaultCapacity)
            If maxCapacity < 1 Then
                Throw New ArgumentOutOfRangeException(NameOf(maxCapacity), "Cache capacity must be at least 1.")
            End If
            _capacity = maxCapacity
        End Sub

        Public ReadOnly Property Capacity As Integer
            Get
                Return _capacity
            End Get
        End Property

        Public ReadOnly Property Count As Integer
            Get
                SyncLock _syncRoot
                    Return _entries.Count
                End SyncLock
            End Get
        End Property

        ''' <summary>
        ''' Retrieves or creates a cached Font for the given FontEntry at the specified point size.
        ''' </summary>
        Public Function GetFont(entry As FontEntry, emSize As Single) As Font
            ThrowIfDisposed()
            ValidateEmSize(emSize)

            If entry Is Nothing Then
                Return GetFallbackFont(emSize, FontStyle.Regular)
            End If

            Dim primaryFamily = ResolvePrimaryFamily(entry)
            Dim secondaryFamily = If(
                Not String.IsNullOrWhiteSpace(entry.FamilyName) AndAlso
                Not String.Equals(primaryFamily, entry.FamilyName, StringComparison.OrdinalIgnoreCase),
                entry.FamilyName,
                Nothing)

            Return GetFontInternal(primaryFamily, entry.GdiFamilyNameCandidates, secondaryFamily, emSize, entry.GdiStyle)
        End Function

        ''' <summary>
        ''' Retrieves or creates a cached Font for the specified family name, point size, and style.
        ''' </summary>
        Public Function GetFont(familyName As String, emSize As Single, Optional style As FontStyle = FontStyle.Regular) As Font
            ThrowIfDisposed()
            ValidateEmSize(emSize)

            Return GetFontInternal(familyName, Nothing, Nothing, emSize, style)
        End Function

        Private Function GetFontInternal(
            familyName As String,
            candidateFamilyNames As IReadOnlyList(Of String),
            secondaryFamilyName As String,
            emSize As Single,
            style As FontStyle
        ) As Font
            Dim normalizedFamily = If(familyName, String.Empty).Trim()
            If String.IsNullOrEmpty(normalizedFamily) Then
                Return GetFallbackFont(emSize, style)
            End If

            Dim normalizedSecondary = If(secondaryFamilyName, String.Empty).Trim()
            Dim key As New FontCacheKey(normalizedFamily, emSize, style)

            SyncLock _syncRoot
                ThrowIfDisposed()

                Dim existingNode As LinkedListNode(Of CacheNode) = Nothing
                If _entries.TryGetValue(key, existingNode) Then
                    MoveToFront(existingNode)
                    Return existingNode.Value.Font
                End If

                Dim createdFont = CreateSafeFont(normalizedFamily, candidateFamilyNames, normalizedSecondary, emSize, style)
                Dim newNode As New LinkedListNode(Of CacheNode)(New CacheNode(key, createdFont))
                _lruOrder.AddFirst(newNode)
                _entries(key) = newNode

                EvictIfNeeded()
                Return createdFont
            End SyncLock
        End Function

        ''' <summary>
        ''' Retrieves or creates a cached system UI fallback Font at the specified point size and style.
        ''' </summary>
        Public Function GetFallbackFont(emSize As Single, Optional style As FontStyle = FontStyle.Regular) As Font
            ThrowIfDisposed()
            ValidateEmSize(emSize)

            Return GetFontInternal(SystemUiFamilyName, Nothing, Nothing, emSize, style)
        End Function

        ''' <summary>
        ''' Disposes all cached Font instances and empties the cache.
        ''' </summary>
        Public Sub Clear()
            SyncLock _syncRoot
                For Each node As CacheNode In _lruOrder
                    node.Font.Dispose()
                Next
                _lruOrder.Clear()
                _entries.Clear()
            End SyncLock
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            SyncLock _syncRoot
                If _disposed Then
                    Return
                End If
                _disposed = True

                For Each node As CacheNode In _lruOrder
                    node.Font.Dispose()
                Next
                _lruOrder.Clear()
                _entries.Clear()
            End SyncLock
        End Sub

        Private Sub MoveToFront(node As LinkedListNode(Of CacheNode))
            If node IsNot _lruOrder.First Then
                _lruOrder.Remove(node)
                _lruOrder.AddFirst(node)
            End If
        End Sub

        Private Sub EvictIfNeeded()
            While _entries.Count > _capacity AndAlso _lruOrder.Last IsNot Nothing
                Dim tail = _lruOrder.Last
                _lruOrder.RemoveLast()
                _entries.Remove(tail.Value.Key)
                tail.Value.Font.Dispose()
            End While
        End Sub

        Private Sub ThrowIfDisposed()
            If _disposed Then
                Throw New ObjectDisposedException(NameOf(FontRenderCache))
            End If
        End Sub

        Private Shared Sub ValidateEmSize(emSize As Single)
            If Single.IsNaN(emSize) OrElse Single.IsInfinity(emSize) OrElse emSize <= 0.0F OrElse emSize > MaxEmSize Then
                Throw New ArgumentOutOfRangeException(NameOf(emSize), $"Font size must be a positive finite number up to {MaxEmSize}.")
            End If
        End Sub

        Private Shared Function ResolvePrimaryFamily(entry As FontEntry) As String
            If Not String.IsNullOrWhiteSpace(entry.GdiFamilyName) Then
                Return entry.GdiFamilyName
            End If

            If entry.GdiFamilyNameCandidates IsNot Nothing Then
                For Each candidate As String In entry.GdiFamilyNameCandidates
                    If Not String.IsNullOrWhiteSpace(candidate) Then
                        Return candidate
                    End If
                Next
            End If

            Return entry.FamilyName
        End Function

        Private Shared Function CreateSafeFont(
            familyName As String,
            candidateFamilyNames As IReadOnlyList(Of String),
            secondaryFamilyName As String,
            emSize As Single,
            requestedStyle As FontStyle
        ) As Font
            Dim font = TryCreateFromFamilyName(familyName, emSize, requestedStyle)
            If font IsNot Nothing Then
                Return font
            End If

            Dim tried As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            tried.Add(familyName)

            If candidateFamilyNames IsNot Nothing Then
                For Each candidate As String In candidateFamilyNames
                    Dim trimmed = If(candidate, String.Empty).Trim()
                    If String.IsNullOrEmpty(trimmed) OrElse Not tried.Add(trimmed) Then
                        Continue For
                    End If

                    font = TryCreateFromFamilyName(trimmed, emSize, requestedStyle)
                    If font IsNot Nothing Then
                        Return font
                    End If
                Next
            End If

            If Not String.IsNullOrEmpty(secondaryFamilyName) AndAlso tried.Add(secondaryFamilyName) Then
                font = TryCreateFromFamilyName(secondaryFamilyName, emSize, requestedStyle)
                If font IsNot Nothing Then
                    Return font
                End If
            End If

            If tried.Add(SystemUiFamilyName) Then
                font = TryCreateFromFamilyName(SystemUiFamilyName, emSize, requestedStyle)
                If font IsNot Nothing Then
                    Return font
                End If
            End If

            Using genericSans = FontFamily.GenericSansSerif
                Return New Font(genericSans, emSize, FontStyle.Regular, GraphicsUnit.Point)
            End Using
        End Function

        Private Shared Function TryCreateFromFamilyName(familyName As String, emSize As Single, requestedStyle As FontStyle) As Font
            If String.IsNullOrWhiteSpace(familyName) Then
                Return Nothing
            End If

            Try
                Using family As New FontFamily(familyName)
                    Dim resolvedStyle As FontStyle
                    If TryResolveAvailableStyle(family, requestedStyle, resolvedStyle) Then
                        Return New Font(family, emSize, resolvedStyle, GraphicsUnit.Point)
                    End If
                End Using
            Catch ex As ArgumentException
                ' Family not available in GDI+ or invalid style
            Catch ex As ExternalException
                ' GDI+ generic error for damaged or unsupported font files
            End Try

            Return Nothing
        End Function

        Private Shared Function TryResolveAvailableStyle(
            family As FontFamily,
            requestedStyle As FontStyle,
            ByRef resolvedStyle As FontStyle
        ) As Boolean
            If family.IsStyleAvailable(requestedStyle) Then
                resolvedStyle = requestedStyle
                Return True
            End If

            ' Graceful degradation for Bold+Italic before falling back to Regular
            If (requestedStyle And FontStyle.Bold) = FontStyle.Bold AndAlso
               (requestedStyle And FontStyle.Italic) = FontStyle.Italic Then
                If family.IsStyleAvailable(FontStyle.Bold) Then
                    resolvedStyle = FontStyle.Bold
                    Return True
                End If
                If family.IsStyleAvailable(FontStyle.Italic) Then
                    resolvedStyle = FontStyle.Italic
                    Return True
                End If
            End If

            For Each candidate As FontStyle In StyleFallbackOrder
                If candidate <> requestedStyle AndAlso family.IsStyleAvailable(candidate) Then
                    resolvedStyle = candidate
                    Return True
                End If
            Next

            resolvedStyle = FontStyle.Regular
            Return False
        End Function

        Private Shared Function ResolveSystemUiFamilyName() As String
            Using msgFont = SystemFonts.MessageBoxFont
                If msgFont IsNot Nothing AndAlso msgFont.FontFamily IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(msgFont.FontFamily.Name) Then
                    Return msgFont.FontFamily.Name
                End If
            End Using
            Using genericSans = FontFamily.GenericSansSerif
                Return genericSans.Name
            End Using
        End Function

        Private Structure FontCacheKey
            Implements IEquatable(Of FontCacheKey)

            Public ReadOnly FamilyName As String
            Public ReadOnly SizeHundredths As Integer
            Public ReadOnly Style As FontStyle

            Public Sub New(familyName As String, emSize As Single, style As FontStyle)
                Me.FamilyName = familyName
                Me.SizeHundredths = CInt(Math.Round(emSize * 100.0F))
                Me.Style = style
            End Sub

            Public Overloads Function Equals(other As FontCacheKey) As Boolean Implements IEquatable(Of FontCacheKey).Equals
                Return SizeHundredths = other.SizeHundredths AndAlso
                       Style = other.Style AndAlso
                       StringComparer.OrdinalIgnoreCase.Equals(FamilyName, other.FamilyName)
            End Function

            Public Overrides Function Equals(obj As Object) As Boolean
                If TypeOf obj Is FontCacheKey Then
                    Return Equals(DirectCast(obj, FontCacheKey))
                End If
                Return False
            End Function

            Public Overrides Function GetHashCode() As Integer
                Dim hash As New HashCode()
                hash.Add(FamilyName, StringComparer.OrdinalIgnoreCase)
                hash.Add(SizeHundredths)
                hash.Add(Style)
                Return hash.ToHashCode()
            End Function

        End Structure

        Private NotInheritable Class CacheNode
            Public ReadOnly Key As FontCacheKey
            Public ReadOnly Font As Font

            Public Sub New(key As FontCacheKey, font As Font)
                Me.Key = key
                Me.Font = font
            End Sub
        End Class

    End Class

End Namespace

