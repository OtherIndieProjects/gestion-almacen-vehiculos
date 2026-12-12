using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using GestionAlmacenVehiculos.PC.Labels;
using GestionAlmacenVehiculos.PC.Localization;
using GestionAlmacenVehiculos.Shared.Logi;

namespace GestionAlmacenVehiculos.PC;

public partial class MainWindow
{
    private byte[]? _labelPng;
    private Guid? _labelMaterialId;
    private bool _labelsUiReady;

    private bool IsPassportLabelMode => LabelModeBox.SelectedIndex == 1;

    private void InitLabelsUi()
    {
        if (_labelsUiReady) return;
        _labelsUiReady = true;
        LabelMediaBox.ItemsSource = LabelMediaPreset.All;
        LabelMediaBox.SelectedIndex = 1; // 58x40
        LabelFormatBox.ItemsSource = LabelSymbology.Formats;
        LabelFormatBox.SelectedItem = "auto";
        RefreshLabelModeItems();
        ApplyLabelModeUi();
    }

    private void RefreshLabelModeItems()
    {
        var idx = Math.Max(0, LabelModeBox.SelectedIndex);
        LabelModeBox.ItemsSource = new[]
        {
            Loc.Instance["LabelModeSymbol"],
            Loc.Instance["LabelModePassport"],
        };
        LabelModeBox.SelectedIndex = Math.Min(idx, 1);
    }

    private void LabelModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_labelsUiReady) return;
        ApplyLabelModeUi();
    }

    private void ApplyLabelModeUi()
    {
        var passport = IsPassportLabelMode;
        LabelFormatPanel.Visibility = passport ? Visibility.Collapsed : Visibility.Visible;
        LabelModelPanel.Visibility = passport ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LabelMediaBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var custom = LabelMediaBox.SelectedItem is LabelMediaPreset { Id: "custom" };
        LabelCustomWidthBox.IsEnabled = custom;
        LabelCustomHeightBox.IsEnabled = custom;
    }

    private async void LabelResolve_Click(object sender, RoutedEventArgs e)
    {
        if (!_rt.Client.IsAuthenticated)
        {
            MessageBox.Show(this, Loc.Instance["NeedLogin"], Loc.Instance["Error"], MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var bin = (LabelBinBox.Text ?? "").Trim();
        if (bin.Length == 0)
        {
            LabelStatusText.Text = Loc.Instance["LabelNeedBin"];
            return;
        }

        if (!TryBeginBusy()) return;
        try
        {
            var device = await _rt.Client.ScanAsync(bin);
            if (device?.Kind is "Scale" or "Dimensioner" or "Infrared" or "Rfid")
            {
                LabelStatusText.Text = string.IsNullOrWhiteSpace(device.ResolvedLabel) ? device.Kind : device.ResolvedLabel;
                return;
            }

            var current = await _rt.Mapper.GetCurrentAsync();
            var hit = current.FirstOrDefault(v =>
                string.Equals(v.Bin, bin, StringComparison.OrdinalIgnoreCase));
            if (hit is null)
            {
                _labelMaterialId = null;
                LabelStatusText.Text = Loc.Instance["LabelBinUnknown"];
                if (string.IsNullOrWhiteSpace(LabelTitleBox.Text))
                    LabelTitleBox.Text = bin;
                return;
            }

            LabelTitleBox.Text = string.IsNullOrWhiteSpace(hit.Model) ? bin : hit.Model;
            LabelModelBox.Text = hit.Model;
            LabelBinBox.Text = hit.Bin;

            var materials = await _rt.Client.ListMaterialsAsync();
            var modelCode = NormalizeModelCode(hit.Model);
            var mat = materials.FirstOrDefault(m =>
                string.Equals(m.Code, modelCode, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.DisplayName, hit.Model, StringComparison.OrdinalIgnoreCase));
            _labelMaterialId = mat?.Id;

            LabelStatusText.Text = _labelMaterialId is null
                ? Loc.Instance["LabelResolveNoMaterial"]
                : Loc.Instance["LabelResolveOk"];
            await BuildLabelPreviewAsync();
        }
        catch (Exception ex)
        {
            LabelStatusText.Text = Loc.Instance.FormatError(ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void LabelPreview_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBeginBusy()) return;
        try
        {
            await BuildLabelPreviewAsync();
            LabelStatusText.Text = Loc.Instance["LabelPreviewOk"];
        }
        catch (GlobalLabelFitException fit)
        {
            OfferLargerMedia(fit);
        }
        catch (Exception ex)
        {
            LabelStatusText.Text = Loc.Instance.FormatError(ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void LabelPrint_Click(object sender, RoutedEventArgs e)
    {
        if (!TryBeginBusy()) return;
        try
        {
            await BuildLabelPreviewAsync();
            if (_labelPng is null)
                throw new InvalidOperationException("label_png_failed");
            if (!int.TryParse(LabelCopiesBox.Text?.Trim(), out var copies) || copies < 1)
                copies = 1;
            var (widthMm, heightMm) = ResolveLabelMediaMm();
            var printed = LabelPrintService.PrintPng(
                this,
                _labelPng,
                widthMm,
                heightMm,
                copies,
                LabelTitleBox.Text);
            LabelStatusText.Text = printed ? Loc.Instance["LabelPrintOk"] : Loc.Instance["LabelPrintCancel"];
        }
        catch (GlobalLabelFitException fit)
        {
            OfferLargerMedia(fit);
        }
        catch (Exception ex)
        {
            LabelStatusText.Text = Loc.Instance.FormatError(ex);
            MessageBox.Show(this, Loc.Instance.FormatError(ex), Loc.Instance["Error"], MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OfferLargerMedia(GlobalLabelFitException fit)
    {
        var msg = string.Format(
            CultureInfo.CurrentCulture,
            Loc.Instance["LabelFitSuggest"],
            fit.RecommendedWidthMm.ToString("0.##", CultureInfo.InvariantCulture),
            fit.RecommendedHeightMm.ToString("0.##", CultureInfo.InvariantCulture));
        LabelStatusText.Text = msg;
        if (MessageBox.Show(
                this,
                msg,
                Loc.Instance["LabelFitTitle"],
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        LabelMediaBox.SelectedItem = LabelMediaPreset.All.First(m => m.Id == "custom");
        LabelCustomWidthBox.Text = fit.RecommendedWidthMm.ToString("0.##", CultureInfo.InvariantCulture);
        LabelCustomHeightBox.Text = fit.RecommendedHeightMm.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private async Task BuildLabelPreviewAsync()
    {
        if (!_rt.Client.IsAuthenticated)
            throw new InvalidOperationException("need_login");

        var (widthMm, heightMm) = ResolveLabelMediaMm();

        if (IsPassportLabelMode)
        {
            var materialId = await ResolveMaterialIdAsync();
            if (materialId is not Guid id)
                throw new InvalidOperationException("label_need_material");

            _labelPng = await _rt.Client.GetGlobalLabelPngAsync(
                id,
                "passport",
                "portrait",
                widthMm,
                heightMm,
                203);
            LabelPreviewImage.Source = LoadPngBitmap(_labelPng);
            return;
        }

        var code = (LabelBinBox.Text ?? "").Trim();
        if (code.Length == 0)
            throw new InvalidOperationException("label_need_code");

        var format = ResolveLabelFormat(code);
        var (pxW, pxH) = SymbolPixelsForMedia(widthMm, heightMm);
        _labelPng = await _rt.Client.GetLabelPngAsync(format, code, pxW, pxH, 203);
        LabelPreviewImage.Source = LoadPngBitmap(_labelPng);
    }

    private async Task<Guid?> ResolveMaterialIdAsync()
    {
        if (_labelMaterialId is Guid known)
            return known;

        var model = (LabelModelBox.Text ?? "").Trim();
        if (model.Length == 0)
            return null;

        var materials = await _rt.Client.ListMaterialsAsync();
        var code = NormalizeModelCode(model);
        var mat = materials.FirstOrDefault(m =>
            string.Equals(m.Code, code, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.DisplayName, model, StringComparison.OrdinalIgnoreCase));
        _labelMaterialId = mat?.Id;
        return _labelMaterialId;
    }

    private (double WidthMm, double HeightMm) ResolveLabelMediaMm()
    {
        var media = LabelMediaBox.SelectedItem as LabelMediaPreset ?? LabelMediaPreset.All[0];
        var widthMm = media.Id == "custom"
            ? ParseMm(LabelCustomWidthBox.Text, 70)
            : media.WidthMm;
        var heightMm = media.Id == "custom"
            ? ParseMm(LabelCustomHeightBox.Text, 40)
            : media.HeightMm;
        return (widthMm, heightMm);
    }

    private string ResolveLabelFormat(string code)
    {
        var selected = LabelFormatBox.SelectedItem as string ?? "auto";
        return string.Equals(selected, "auto", StringComparison.OrdinalIgnoreCase)
            ? LabelSymbology.AutoFormat(code)
            : selected;
    }

    private static (int Width, int Height) SymbolPixelsForMedia(double widthMm, double heightMm)
    {
        const double dpi = 203;
        var w = (int)Math.Round(widthMm / 25.4 * dpi);
        var h = (int)Math.Round(heightMm / 25.4 * dpi * 0.55);
        return (Math.Max(80, w), Math.Max(40, h));
    }

    private static BitmapSource LoadPngBitmap(byte[] png)
    {
        using var ms = new MemoryStream(png);
        var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        frame.Freeze();
        return frame;
    }

    private static double ParseMm(string? text, double fallback) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 10
            ? v
            : fallback;

    private static string NormalizeModelCode(string? model)
    {
        var s = (model ?? "").Trim();
        if (s.Length == 0) return "";
        var chars = s.Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.').Take(40);
        return string.Concat(chars);
    }
}
