// CK Git Bridge - session backups from Creation Kit editors to Git repositories.
// Copyright (C) 2026 CK Git Bridge Contributors
// SPDX-License-Identifier: GPL-3.0-only
//
// This program is free software: you can redistribute it and/or modify it
// under the terms of version 3 of the GNU General Public License.
// This program is distributed without any warranty. See LICENSE.txt for details.

using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace CKGitBridge;

internal static class UiTheme
{
    private static readonly PrivateFontCollection PrivateFonts = new();
    private static readonly List<string> GdiFontFiles = [];
    private static readonly FontFamily InconsolataFamily;
    private static readonly FontFamily RobotoFamily;

    public static readonly Color Canvas = Color.FromArgb(42, 50, 65);
    public static readonly Color Sidebar = Color.FromArgb(31, 38, 50);
    public static readonly Color Slate = Color.FromArgb(87, 92, 101);
    public static readonly Color SlateHover = Color.FromArgb(102, 108, 118);
    public static readonly Color White = Color.FromArgb(248, 248, 248);
    public static readonly Color Ink = Color.FromArgb(31, 38, 50);
    public static readonly Color Muted = Color.FromArgb(168, 171, 177);
    public static readonly Color Warning = Color.FromArgb(222, 161, 137);
    public static readonly Color Divider = Color.FromArgb(52, 61, 76);

    static UiTheme()
    {
        LoadEmbeddedFont("Inconsolata-Regular.ttf");
        LoadEmbeddedFont("Inconsolata-Bold.ttf");
        LoadEmbeddedFont("Roboto-Regular.ttf");
        InconsolataFamily = FindFamily("Inconsolata");
        RobotoFamily = FindFamily("Roboto");
    }

    public static Font Mono(float size = 9.5F, FontStyle style = FontStyle.Regular) =>
        new(InconsolataFamily, size, style, GraphicsUnit.Point);

    public static Font Logo(float size = 9.5F, FontStyle style = FontStyle.Regular) =>
        new(RobotoFamily, size, style, GraphicsUnit.Point);

    private static FontFamily FindFamily(string expectedName)
    {
        return PrivateFonts.Families.FirstOrDefault(family => family.Name.Equals(expectedName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Could not find bundled font family {expectedName}. Loaded families: {string.Join(", ", PrivateFonts.Families.Select(family => family.Name))}.");
    }

    private static void LoadEmbeddedFont(string fileName)
    {
        var assembly = typeof(UiTheme).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith(fileName, StringComparison.OrdinalIgnoreCase));
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Could not load embedded font {fileName}.");
        var fontDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CK Git Bridge", "Fonts");
        Directory.CreateDirectory(fontDirectory);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var bytes = buffer.ToArray();
        var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..12];
        var fontPath = Path.Combine(fontDirectory,
            $"{Path.GetFileNameWithoutExtension(fileName)}-{fingerprint}{Path.GetExtension(fileName)}");
        if (!File.Exists(fontPath)) File.WriteAllBytes(fontPath, bytes);

        PrivateFonts.AddFontFile(fontPath);
        const uint privateFont = 0x10;
        if (AddFontResourceEx(fontPath, privateFont, IntPtr.Zero) == 0)
            throw new InvalidOperationException($"Windows could not register bundled font {fileName}.");
        GdiFontFiles.Add(fontPath);
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int AddFontResourceEx(string fileName, uint flags, IntPtr reserved);

    public static void StyleButton(Button button, bool primary = false, int height = 34)
    {
        button.AutoSize = false;
        button.Height = height;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.White : SlateHover;
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(226, 226, 226) : Color.FromArgb(70, 76, 87);
        button.BackColor = primary ? White : Sidebar;
        button.ForeColor = primary ? Ink : White;
        button.Font = Mono(9F);
        button.Cursor = Cursors.Hand;
        button.UseVisualStyleBackColor = false;
    }

    public static void StyleInput(Control control)
    {
        control.BackColor = Color.White;
        control.ForeColor = Color.FromArgb(130, 130, 130);
        control.Font = Mono(9F);
        if (control is TextBox box)
        {
            box.BorderStyle = BorderStyle.FixedSingle;
            box.Margin = new Padding(4, 8, 8, 8);
        }
        else if (control is ComboBox combo)
        {
            combo.FlatStyle = FlatStyle.Flat;
            combo.Margin = new Padding(4, 8, 8, 8);
        }
    }

    public static Region RoundedRegion(Rectangle bounds, int radius)
    {
        var diameter = radius * 2;
        using var path = new GraphicsPath();
        path.StartFigure();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter - 1, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter - 1, bounds.Bottom - diameter - 1, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter - 1, diameter, diameter, 90, 90);
        path.CloseFigure();
        return new Region(path);
    }

    public static void StyleDialog(Form form, Button? primaryButton = null)
    {
        form.BackColor = Canvas;
        form.ForeColor = White;
        form.Font = Mono(9F);
        StyleChildren(form);
        if (primaryButton is not null) StyleButton(primaryButton, primary: true, height: 34);
    }

    private static void StyleChildren(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            switch (child)
            {
                case Panel or TableLayoutPanel or FlowLayoutPanel:
                    child.BackColor = Canvas;
                    child.ForeColor = White;
                    break;
                case Label label:
                    label.ForeColor = White;
                    label.BackColor = Canvas;
                    break;
                case TextBox or ComboBox:
                    StyleInput(child);
                    break;
                case ListView list:
                    list.BackColor = White;
                    list.ForeColor = Ink;
                    list.BorderStyle = BorderStyle.None;
                    list.Font = Mono(8.5F);
                    break;
                case Button button:
                    StyleButton(button, height: 34);
                    break;
            }
            if (child.HasChildren) StyleChildren(child);
        }
    }
}

internal sealed class SectionButton : Button
{
    private bool _active;

    public bool Active
    {
        get => _active;
        set { _active = value; Invalidate(); }
    }

    public SectionButton(string text)
    {
        Text = text.ToUpperInvariant();
        Width = 104;
        Height = 38;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = UiTheme.Canvas;
        ForeColor = UiTheme.Muted;
        Font = UiTheme.Mono(9F);
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(UiTheme.Canvas);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
            Active ? UiTheme.White : UiTheme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (Active)
        {
            using var pen = new Pen(UiTheme.White, 2F);
            e.Graphics.DrawLine(pen, 18, Height - 3, Width - 18, Height - 3);
        }
    }
}

internal sealed class DoubleBufferedPanel : Panel
{
    public DoubleBufferedPanel() => DoubleBuffered = true;
}
