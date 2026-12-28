using System.Globalization;
using System.IO;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chowme.Controls;
using Chowme.Core;
using Chowme.Services;

namespace Chowme;

/// <summary>Model statistics window: objects, vertices, edges, faces, triangles and animations.</summary>
public partial class StatsWindow : Window
{
    private readonly ModelScene _scene;
    private TextBlock? _edgesValue;
    private QaReport? _qa;
    private bool _closed;

    public StatsWindow(ModelScene scene)
    {
        _scene = scene;
        InitializeComponent();
        Title = Loc.T("stats.title") + " — Chowme 3D";
        HeaderTitle.Text = Loc.T("stats.title");
        FileNameText.Text = scene.FileName;
        FileNameText.ToolTip = scene.FilePath;
        CloseBtn.Content = Loc.T("stats.close");
        NoteText.Text = Loc.T("stats.note");

        BuildRows();
        BuildQaSection();
        ViewportHost.LogDiag($"stats-rows rows={StatsGrid.RowDefinitions.Count} file={_scene.FileName}");
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) => _closed = true;
        Loaded += async (_, _) => await ComputeEdgesAsync();
    }

    private void BuildRows()
    {
        var culture = Loc.Culture;
        long fileSize = _scene.FileSizeBytes;
        if (fileSize <= 0 && !string.IsNullOrWhiteSpace(_scene.FilePath) && File.Exists(_scene.FilePath))
        {
            try { fileSize = new FileInfo(_scene.FilePath).Length; } catch { /* ignore */ }
        }
        string format = string.IsNullOrWhiteSpace(_scene.FormatName)
            ? FileFormats.FriendlyName(Path.GetExtension(_scene.FileName))
            : _scene.FormatName;
        string dims = "—";
        if (!_scene.Bounds.IsEmpty)
        {
            var size = _scene.Bounds.Size;
            dims = string.Format(culture, "{0:0.###} × {1:0.###} × {2:0.###}", size.X, size.Y, size.Z);
        }

        AddRow(Loc.T("stats.file"), _scene.FileName, _scene.FilePath);
        AddRow(Loc.T("stats.format"), format);
        AddRow(Loc.T("stats.size"), FormatBytes(fileSize));
        AddRow(Loc.T("stats.objects"), _scene.Nodes.Count.ToString("N0", culture));
        AddRow(Loc.T("stats.meshes"), _scene.MeshCount.ToString("N0", culture));
        AddRow(Loc.T("stats.vertices"), ((long)_scene.TotalVertices).ToString("N0", culture));
        _edgesValue = AddRow(Loc.T("stats.edges"), Loc.T("stats.calculating"));
        AddRow(Loc.T("stats.faces"), _scene.TotalFaces.ToString("N0", culture));
        AddRow(Loc.T("stats.triangles"), ((long)_scene.TotalTriangles).ToString("N0", culture));
        AddRow(Loc.T("stats.materials"), _scene.MaterialCount.ToString("N0", culture));
        AddRow(Loc.T("stats.textures"), _scene.TextureCount.ToString("N0", culture));
        long rawTextureBytes = 0, bc7TextureBytes = 0;
        foreach (var tex in _scene.Textures.Distinct())
        {
            if (tex.Width <= 0 || tex.Height <= 0) continue;
            rawTextureBytes += (long)tex.Width * tex.Height * 4;
            bc7TextureBytes += EstimateBc7Bytes(tex.Width, tex.Height);
        }
        AddRow(Loc.T("stats.texMemory"), FormatBytes(rawTextureBytes));
        string bc7Text = FormatBytes(bc7TextureBytes);
        if (rawTextureBytes > 0) bc7Text += string.Format(culture, " (−{0:0}%)", (1.0 - (double)bc7TextureBytes / rawTextureBytes) * 100.0);
        AddRow(Loc.T("stats.texMemoryBc7"), bc7Text);
        int totalBones = 0, totalMorphs = 0;
        foreach (var mesh in _scene.Meshes)
        {
            totalBones += mesh.Skin?.BoneNodes.Length ?? 0;
            totalMorphs += mesh.MorphTargets.Count;
        }
        AddRow(Loc.T("stats.bones"), totalBones.ToString("N0", culture));
        AddRow(Loc.T("stats.morphs"), totalMorphs.ToString("N0", culture));
        int playable = _scene.Animations.Count(a => a.Playable);
        AddRow(Loc.T("stats.animations"), _scene.Animations.Count.ToString("N0", culture),
            Loc.T("stats.playable") + ": " + playable.ToString("N0", culture));
        AddRow(Loc.T("stats.dimensions"), dims);
        if (_scene.Vrm is { } vrm)
        {
            AddRow(Loc.T("vrm.spec"), string.IsNullOrWhiteSpace(vrm.SpecVersion) ? "—" : vrm.SpecVersion);
            AddRow(Loc.T("vrm.title"), string.IsNullOrWhiteSpace(vrm.Title) ? "—" : vrm.Title);
            if (!string.IsNullOrWhiteSpace(vrm.Version)) AddRow(Loc.T("vrm.version"), vrm.Version);
            AddRow(Loc.T("vrm.authors"), vrm.Authors.Count > 0 ? string.Join(", ", vrm.Authors) : "—");
            if (!string.IsNullOrWhiteSpace(vrm.License)) AddRow(Loc.T("vrm.license"), vrm.License);
            if (!string.IsNullOrWhiteSpace(vrm.AllowedUsage)) AddRow(Loc.T("vrm.usage"), vrm.AllowedUsage);
            if (!string.IsNullOrWhiteSpace(vrm.CommercialUsage)) AddRow(Loc.T("vrm.commercial"), vrm.CommercialUsage);
            if (vrm.HumanoidBones > 0) AddRow(Loc.T("vrm.bones"), vrm.HumanoidBones.ToString("N0", culture));
            if (vrm.ToonMaterialCount > 0) AddRow(Loc.T("vrm.toon"), vrm.ToonMaterialCount.ToString("N0", culture));
        }
        AddRow(Loc.T("stats.import"), _scene.ImportSeconds.ToString("0.00", culture) + " s");
        if (_scene.Warnings.Count > 0)
            AddRow(Loc.T("stats.warnings"), _scene.Warnings.Count.ToString("N0", culture), string.Join("\n", _scene.Warnings));

        // Per-mesh breakdown
        AddRow(Loc.T("stats.meshesList"), "");
        int shown = 0;
        for (int i = 0; i < _scene.Meshes.Count && shown < 80; i++)
        {
            var mesh = _scene.Meshes[i];
            int verts = mesh.WorldVertices.Length > 0 ? mesh.WorldVertices.Length : mesh.Vertices.Length;
            int tris = mesh.Indices.Length / 3;
            string? matName = _scene.Materials.Count > 0 ? _scene.GetMaterial(mesh.MaterialIndex)?.Name : null;
            string label = $"#{i + 1} {(string.IsNullOrWhiteSpace(mesh.Name) ? Loc.T("meshTex.noMesh") : mesh.Name)}";
            string value = string.Format(culture, "{0:N0} v · {1:N0} t", verts, tris);
            if (mesh.IsSkinned) value += " · skin";
            if (mesh.MorphTargets.Count > 0) value += $" · {mesh.MorphTargets.Count} morph";
            AddRow(label, value, matName);
            shown++;
        }
        if (_scene.Meshes.Count > shown)
            AddRow("…", $"+{_scene.Meshes.Count - shown}");
    }

    private void BuildQaSection()
    {
        QaHeader.Text = Loc.T("qa.title");
        QaNote.Text = Loc.T("qa.note");
        ExportQaBtn.Content = Loc.T("qa.export");
        try
        {
            _qa = AssetQa.Analyze(_scene);
        }
        catch
        {
            _qa = null;
            QaNote.Text = Loc.T("qa.note");
            return;
        }
        var warnBrush = new SolidColorBrush(Color.FromRgb(255, 179, 107));
        warnBrush.Freeze();
        var normalBrush = (Brush)FindResource("TextDimBrush");
        foreach (var check in _qa.Checks)
        {
            int row = QaGrid.RowDefinitions.Count;
            QaGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock
            {
                Text = Loc.T("qa.check." + check.Id),
                FontSize = 11.5,
                Foreground = normalBrush,
                Margin = new Thickness(0, 1, 10, 1),
                VerticalAlignment = VerticalAlignment.Center
            };
            var value = new TextBlock
            {
                Text = Loc.T(check.Status == QaStatus.Warn ? "qa.warn" : "qa.ok") + " · " + check.Value,
                FontSize = 11.5,
                Foreground = check.Status == QaStatus.Warn ? warnBrush : normalBrush,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextAlignment = TextAlignment.Right,
                ToolTip = string.IsNullOrEmpty(check.Detail) ? null : check.Detail,
                Margin = new Thickness(0, 1, 0, 1)
            };
            Grid.SetRow(label, row);
            Grid.SetColumn(label, 0);
            Grid.SetRow(value, row);
            Grid.SetColumn(value, 1);
            QaGrid.Children.Add(label);
            QaGrid.Children.Add(value);
        }
        ViewportHost.LogDiag($"stats-qa checks={_qa.Checks.Count} warnings={_qa.Checks.Count(c => c.Status == QaStatus.Warn)}");
    }

    private void OnExportQaClick(object sender, RoutedEventArgs e)
    {
        if (_qa == null) return;
        try
        {
            var dlg = new SaveFileDialog
            {
                Title = Loc.T("qa.export.title"),
                Filter = Loc.T("qa.export.filter"),
                DefaultExt = ".txt",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = Path.GetFileNameWithoutExtension(_scene.FileName) + "_qa.txt",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (dlg.ShowDialog(this) != true) return;
            string path = dlg.FileName;
            bool json = dlg.FilterIndex == 2 || path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
            if (json)
            {
                if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) path += ".json";
                File.WriteAllText(path, _qa.ToJson());
            }
            else
            {
                if (!path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) path += ".txt";
                File.WriteAllText(path, _qa.ToText(id => Loc.T("qa.check." + id), Loc.T("qa.ok"), Loc.T("qa.warn")));
            }
            QaNote.Text = Loc.F("qa.saved", path);
        }
        catch (Exception ex)
        {
            QaNote.Text = Loc.F("qa.saveFailed", ex.Message);
        }
    }

    private static long EstimateBc7Bytes(int width, int height)
    {
        long total = 0;
        int w = Math.Max(1, width), h = Math.Max(1, height);
        int levels = 1 + (int)MathF.Floor(MathF.Log2(Math.Max(w, h)));
        levels = Math.Clamp(levels, 1, 13);
        for (int level = 0; level < levels; level++)
        {
            total += (long)((w + 3) / 4) * ((h + 3) / 4) * 16;
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
        }
        return total;
    }

    private TextBlock AddRow(string label, string value, string? tooltip = null)
    {
        int row = StatsGrid.RowDefinitions.Count;
        StatsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var labelBlock = new TextBlock
        {
            Text = label,
            Foreground = (Brush)FindResource("TextDimBrush"),
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 16, 7)
        };
        Grid.SetRow(labelBlock, row);
        Grid.SetColumn(labelBlock, 0);
        StatsGrid.Children.Add(labelBlock);

        var valueBlock = new TextBlock
        {
            Text = value,
            Foreground = (Brush)FindResource("TextBrush"),
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 0, 7),
            TextAlignment = TextAlignment.Right,
            MaxWidth = 250,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetRow(valueBlock, row);
        Grid.SetColumn(valueBlock, 1);
        if (!string.IsNullOrEmpty(tooltip)) ToolTipService.SetToolTip(valueBlock, tooltip);
        StatsGrid.Children.Add(valueBlock);
        return valueBlock;
    }

    private async Task ComputeEdgesAsync()
    {
        long edges;
        try
        {
            edges = await Task.Run(() =>
            {
                long total = 0;
                foreach (var mesh in _scene.Meshes)
                {
                    var idx = mesh.Indices;
                    if (idx.Length < 3) continue;
                    var set = new HashSet<ulong>();
                    for (int i = 0; i + 2 < idx.Length; i += 3)
                    {
                        uint a = idx[i], b = idx[i + 1], c = idx[i + 2];
                        AddEdge(set, a, b);
                        AddEdge(set, b, c);
                        AddEdge(set, c, a);
                    }
                    total += set.Count;
                }
                return total;
            });
        }
        catch
        {
            edges = -1;
        }

        if (_closed || _edgesValue == null) return;
        _edgesValue.Text = edges >= 0 ? edges.ToString("N0", Loc.Culture) : "—";
        ViewportHost.LogDiag($"stats-edges {_edgesValue.Text}");
    }

    private static void AddEdge(HashSet<ulong> set, uint a, uint b)
    {
        if (a == b) return;
        uint lo = Math.Min(a, b), hi = Math.Max(a, b);
        set.Add(((ulong)lo << 32) | hi);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        return (bytes / (1024.0 * 1024.0)).ToString("0.##", CultureInfo.InvariantCulture) + " MB";
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
