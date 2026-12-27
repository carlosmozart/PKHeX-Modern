using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;

namespace PKHeX.Modern.Views;

/// <summary>
/// Arrastar e soltar de slots:
/// - slot → slot: move/troca (Ctrl ou Shift = copiar; Alt = sobrescrever, origem fica vazia);
/// - pairar sobre as setas de caixa troca de caixa durante o arraste;
/// - arquivo .pk* ou Mystery Gift → slot: importa; arquivo de save em qualquer outro lugar: abre o save;
/// - slot → fora da janela (Explorer, desktop): exporta como arquivo .pk*;
/// - Ctrl+clique marca/desmarca, Shift+clique marca um intervalo (selecao multipla); arrastar um marcado leva o grupo.
/// No toque (segurar e mover), o arraste e conduzido aqui, sem o DragDrop: o do Android e o do sistema, que mostra
/// uma copia da tela inteira debaixo do dedo e so aceita copiar.
///
/// É o único reconhecedor de toque dos slots: cada sequência vira uma coisa só, decidida no primeiro movimento.
/// Segurar e mover = arrastar; para o lado antes disso = trocar de caixa (<see cref="BoxSwipe"/>); para cima ou para
/// baixo = rolar; com a seleção ligada, passar o dedo = marcar (ou desmarcar) todos por onde ele passa.
/// </summary>
public sealed class SlotDragController
{
    // Avalonia so aceita letras, digitos e pontos no identificador (com "/" ou "-" lanca excecao).
    private const string Format = "PKHeX.Modern.Slot";
    private static readonly DataFormat<string> SlotFormat = DataFormat.CreateStringApplicationFormat(Format);
    private const double Threshold = 6;

    private readonly Control _window;
    private readonly Func<MainViewModel> _vm;
    private readonly DispatcherTimer _boxHover = new() { Interval = TimeSpan.FromMilliseconds(550) };

    private SlotViewModel? _pressed;
    private PointerPressedEventArgs? _pressArgs; // o arraste comeca a partir do evento do toque inicial
    private bool _released;
    private Point _pressPoint;
    private KeyModifiers _pressMods;
    private SlotViewModel? _dragging;
    private SlotViewModel? _hoverTarget;
    private Button? _hoverArrow;
    private readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(550) };
    private bool _touchPress, _held, _scrolling, _holdStartedSelection;
    private readonly BoxSwipe _swipe;
    private IPointer? _finger;          // o dedo que começou a sequência
    private IPointer? _painting;        // o dedo que está marcando
    private bool? _paintMark;           // marcar ou desmarcar: quem decide é o primeiro Pokémon tocado
    private Point _paintLast;
    private bool _pressedSlot;          // o toque começou num slot (mesmo vazio)
    private Control? _swipeArea;
    private DateTime _pressTime;
    private object? _page;
    private IPointer? _touchDrag; // o dedo que leva o Pokemon (null = nenhum arraste por toque)

    public SlotDragController(Control window, Func<MainViewModel> vm, Func<Controls.BoxPeek?> peek)
    {
        _window = window;
        _vm = vm;
        _swipe = new BoxSwipe(window, peek);
        window.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        window.AddHandler(DragDrop.DragLeaveEvent, (_, _) => { SetHover(null, null); _vm().DragPreview.Hide(); });
        window.AddHandler(DragDrop.DropEvent, OnDrop);
        window.DetachedFromVisualTree += (_, _) => Cancel();
        window.PointerCaptureLost += (_, e) => { if (e.Pointer == _finger) Cancel(); }; // o sistema tomou o toque
        _hold.Tick += (_, _) =>
        {
            _hold.Stop();
            if (_pressed is null || _scrolling || _released) return;
            if (_pressArgs?.Pointer.Captured is null)
            {
                _pressed = null; // a lista ja pegou o dedo para rolar: nao e "segurar" (ligava a selecao no meio da rolagem)
                return;
            }
            _held = true;
            if (_pressed.IsParty)
            {
                SetHover(_pressed, null); // a equipe nao tem selecao: o destaque mostra que ja da para arrastar
                return;
            }
            _holdStartedSelection = !_vm().TouchSelectionMode;
            _vm().TouchSelectionMode = true;
            if (!_pressed.IsMarked) _vm().ToggleMark(_pressed, false);
        };
        _boxHover.Tick += (_, _) =>
        {
            _boxHover.Stop();
            if (_hoverArrow is { Command: { } cmd } arrow && cmd.CanExecute(null))
            {
                cmd.Execute(null);
                // Continua passando caixas enquanto estiver sobre a seta. A espera so conta depois de a caixa nova ser
                // desenhada: num aparelho lento, o tempo ja vencido passava varias de uma vez e o Pokemon caia longe.
                Dispatcher.UIThread.Post(() => { if (_hoverArrow == arrow) _boxHover.Start(); }, DispatcherPriority.Background);
            }
        };
    }

    private static SlotViewModel? SlotAt(object? source)
        => (source as Visual)?.GetSelfAndVisualAncestors().OfType<Button>()
            .FirstOrDefault(b => b.DataContext is SlotViewModel)?.DataContext as SlotViewModel;

    private static Button? ArrowAt(object? source)
        => (source as Visual)?.GetSelfAndVisualAncestors().OfType<Button>()
            .FirstOrDefault(b => b.Classes.Contains("boxArrow") || b.Classes.Contains("boxTab"));

    /// <summary>
    /// Larga o gesto no meio, sem mover, trocar nem gravar nada: o sistema tomou o toque, a página mudou ou uma janela abriu.
    /// </summary>
    public void Cancel()
    {
        _hold.Stop();
        if (_held) SetHover(null, null);
        _pressed = null; _pressArgs = null; _finger = null; _painting = null; _paintMark = null; _swipeArea = null;
        _held = false; _released = true;
        if (_swipe.IsActive) _swipe.Cancel(); // a troca já confirmada termina
        EndTouchDrag();
    }

    private bool InGesture => _touchDrag is not null || _painting is not null || _swipe.IsActive;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (InGesture)
        {
            e.Handled = true;
            return; // outro dedo durante o gesto
        }
        _swipe.Finish();
        _pressed = null;
        _hold.Stop(); _held = false; _scrolling = false;
        _touchPress = e.Pointer.Type == PointerType.Touch || !App.ShowShortcuts;
        if (!e.GetCurrentPoint(_window).Properties.IsLeftButtonPressed)
            return;
        _finger = e.Pointer;
        _pressTime = DateTime.UtcNow;
        _pressPoint = e.GetPosition(_window);
        _page = _vm().CurrentPage;
        _swipeArea = e.Pointer.Type == PointerType.Touch ? BoxSwipe.AreaAt(e.Source as Visual) : null;
        var at = SlotAt(e.Source);
        _pressedSlot = at is { IsParty: false };
        if (at is { IsEmpty: false } slot)
        {
            _pressed = slot;
            _pressArgs = e;
            _released = false;
            _pressMods = e.KeyModifiers;
            if (_touchPress) _hold.Start();
        }
    }

    /// <summary>Soltou sem arrastar com Ctrl/Shift: marca o slot em vez de abrir no editor.</summary>
    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer == _finger) { _finger = null; _swipeArea = null; }
        else if (InGesture) { e.Handled = true; return; }
        if (InGesture && _vm().CurrentPage != _page) Cancel();
        if (_painting is not null)
        {
            Paint(e.GetPosition(_window));
            _painting = null; _paintMark = null;
            e.Handled = true;
            return;
        }
        if (_swipe.IsActive)
        {
            _swipe.End(e.GetPosition(_window));
            e.Handled = true;
            return;
        }
        if (_touchDrag is not null)
        {
            e.Handled = true;
            if (e.Pointer == _touchDrag)
                DropTouch(e.GetPosition(_window), e.KeyModifiers);
            return;
        }
        var pressed = _pressed;
        _hold.Stop();
        _pressed = null;
        _pressArgs = null;
        _released = true;
        if (_scrolling) { e.Handled = true; return; }
        if (_held && _dragging is null)
        {
            SetHover(null, null);
            if (pressed is { IsParty: true }) return; // segurou sem arrastar na equipe: abre no editor, como um toque
            e.Handled = true;
            return;
        }
        if (pressed is null || _dragging is not null || pressed.IsParty || SlotAt(e.Source) != pressed)
            return;
        bool shift = _pressMods.HasFlag(KeyModifiers.Shift), ctrl = _pressMods.HasFlag(KeyModifiers.Control);
        if ((!shift && !ctrl && !_vm().TouchSelectionMode) || _pressMods.HasFlag(KeyModifiers.Alt))
            return;
        _vm().ToggleMark(pressed, range: shift);
        e.Handled = true; // o botao nao recebe o clique (nao abre no editor)
    }

    private async void OnMoved(object? sender, PointerEventArgs e)
    {
        if (InGesture && _vm().CurrentPage != _page) Cancel();
        if (_painting is not null || _swipe.IsActive)
        {
            e.PreventGestureRecognition();
            e.Handled = true;
            if (e.Pointer != _finger) return;
            if (_painting is not null) Paint(e.GetPosition(_window)); else _swipe.Move(e.GetPosition(_window));
            return;
        }
        if (_touchPress && !_held && _touchDrag is null && !_scrolling && e.Pointer == _finger && ClaimTouch(e))
            return;
        if (_touchDrag is not null)
        {
            e.PreventGestureRecognition();
            e.Handled = true;
            if (e.Pointer == _touchDrag)
                Over(_window.InputHitTest(e.GetPosition(_window)), e.GetPosition(_window), e.KeyModifiers);
            return;
        }
        // Depois do "segurar", o movimento e do arraste: sem isto, a lista rola e fica com o dedo no meio do caminho.
        if (_held && _pressed is not null)
            e.PreventGestureRecognition();
        if (_pressed is null || _dragging is not null || _pressArgs is not { } press)
            return;
        var d = e.GetPosition(_window) - _pressPoint;
        var threshold = _touchPress ? 18 : Threshold;
        if (Math.Abs(d.X) < threshold && Math.Abs(d.Y) < threshold)
            return;
        // A finger moving before the hold is scrolling, never a drag. The scroll recognizer can take over.
        if (_touchPress && !_held)
        {
            _hold.Stop(); _scrolling = true; _pressed = null;
            return;
        }
        _hold.Stop();
        // Hold then move = drag this Pokemon. If the hold itself turned the selection on, undo it, so the
        // next tap opens the editor again; a selection the user already had keeps dragging the whole group.
        if (_held && _holdStartedSelection)
            _vm().TouchSelectionMode = false;

        _dragging = _pressed;
        _pressed = null;
        // Prévia: sprite seguindo o ponteiro, quantos vão juntos e o que acontece ao soltar
        var preview = _vm().DragPreview;
        preview.Begin(_dragging, _dragging.IsMarked ? Math.Max(1, _vm().MarkedCount) : 1, _touchPress);
        if (_touchPress)
        {
            _touchDrag = e.Pointer;
            e.Pointer.Capture(_window); // o slot de origem pode sair da tela (troca de caixa); a janela nao
            e.Handled = true;
            Over(_window.InputHitTest(e.GetPosition(_window)), e.GetPosition(_window), e.KeyModifiers);
            return;
        }
        try
        {
            var data = new DataTransfer();
            var item = DataTransferItem.Create(SlotFormat, "slot");
            if (await ExportTempFile(_dragging) is { } file)
                item.SetFile(file); // permite soltar no Explorer
            if (_released)
                return; // o botao foi solto enquanto o arquivo era gravado (ex.: duplo clique rapido)
            data.Add(item);
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move | DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex); // um arraste que falha nao pode derrubar o app
        }
        finally
        {
            _dragging = null;
            SetHover(null, null);
            preview.End();
        }
    }

    /// <summary>Antes do "segurar": com a seleção ligada, passar o dedo marca; para o lado, troca de caixa.</summary>
    private bool ClaimTouch(PointerEventArgs e)
    {
        var point = e.GetPosition(_window);
        var delta = point - _pressPoint;
        if (Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) < 14) return false;
        if (_vm().TouchSelectionMode && _pressedSlot)
        {
            _painting = e.Pointer; _paintMark = null; _paintLast = _pressPoint;
            Visit(_pressPoint);
            Paint(point);
        }
        else if (_swipeArea is { } area && BoxSwipe.IsHorizontal(delta) && DateTime.UtcNow - _pressTime < _hold.Interval)
        {
            _swipe.Begin(area, _pressPoint, _pressTime);
            _swipe.Move(point);
        }
        else return false;
        _hold.Stop(); _pressed = null; _pressArgs = null;
        e.Pointer.Capture(_window);
        e.PreventGestureRecognition();
        e.Handled = true;
        return true;
    }

    /// <summary>Marca por onde o dedo passou, em passos curtos: um movimento rápido não pula slots.</summary>
    private void Paint(Point to)
    {
        Vector path = to - _paintLast;
        int steps = Math.Max(1, (int)Math.Ceiling(path.Length / 12));
        for (int i = 1; i <= steps; i++)
            Visit(_paintLast + path * ((double)i / steps));
        _paintLast = to;
    }

    private void Visit(Point point)
    {
        if (SlotAt(_window.InputHitTest(point)) is not { IsEmpty: false, IsParty: false } slot) return;
        _paintMark ??= !slot.IsMarked;
        _vm().SetMark(slot, _paintMark.Value);
    }

    /// <summary>Soltou o dedo: move para o slot debaixo dele (fora de um slot, nada muda).</summary>
    private void DropTouch(Point point, KeyModifiers keys)
    {
        var source = _dragging;
        var target = SlotAt(_window.InputHitTest(point));
        EndTouchDrag();
        if (source is not null && target is not null)
            _ = _vm().MoveSlotAsync(source, target, GetMode(keys));
    }

    private void EndTouchDrag()
    {
        if (_touchDrag is null)
            return;
        _touchDrag = null;
        _dragging = null;
        SetHover(null, null);
        _vm().DragPreview.End();
    }

    /// <summary>Grava o Pokemon num arquivo temporario para o arraste para fora da janela.</summary>
    private async Task<IStorageFile?> ExportTempFile(SlotViewModel slot)
    {
        if (slot.Pkm is not { } pk)
            return null;
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "PKHeX.Modern", "drag");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, CoreAdapter.GetEntityFileName(pk));
            CoreAdapter.ExportEntity(pk, path);
            return TopLevel.GetTopLevel(_window) is { } top ? await top.StorageProvider.TryGetFileFromPathAsync(path) : null;
        }
        catch (Exception)
        {
            return null; // sem arquivo, o arraste interno continua funcionando
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var slot = Over(e.Source, e.GetPosition(_window), e.KeyModifiers);
        if (_dragging is not null)
            e.DragEffects = slot is null ? DragDropEffects.None
                : GetMode(e.KeyModifiers) == DropMode.Copy ? DragDropEffects.Copy : DragDropEffects.Move;
        else
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>O arraste passa por cima de <paramref name="source"/>: destaca o slot (ou a seta de caixa) e move a prévia.</summary>
    private SlotViewModel? Over(object? source, Point point, KeyModifiers keys)
    {
        var slot = SlotAt(source);
        var arrow = _dragging is not null ? ArrowAt(source) : null;
        SetHover(slot, arrow);
        if (_dragging is not null)
            _vm().DragPreview.Move(point, DragPreviewViewModel.Describe(GetMode(keys), slot, _dragging, arrow is not null));
        return slot;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var target = SlotAt(e.Source);
        SetHover(null, null);
        e.Handled = true;

        if (_dragging is { } src)
        {
            if (target is not null)
                _ = _vm().MoveSlotAsync(src, target, GetMode(e.KeyModifiers));
            return;
        }

        if (e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is not { } path)
            return;
        if (target is not null && _vm().HasSave)
            _ = _vm().ImportFileAsync(target, path);
        else
            _ = _vm().OpenAsync(path);
    }

    /// <summary>Ctrl ou Shift = copiar; Alt = sobrescrever (origem fica vazia); sem tecla = mover/trocar.</summary>
    private DropMode GetMode(KeyModifiers keys)
        => _touchPress ? _vm().TouchDropMode : keys.HasFlag(KeyModifiers.Alt) ? DropMode.Overwrite
            : keys.HasFlag(KeyModifiers.Control) || keys.HasFlag(KeyModifiers.Shift) ? DropMode.Copy
            : DropMode.Move;

    private void SetHover(SlotViewModel? slot, Button? arrow)
    {
        if (_hoverTarget != slot)
        {
            if (_hoverTarget is not null)
                _hoverTarget.IsDropTarget = false;
            _hoverTarget = slot;
            if (slot is not null && slot != _dragging)
                slot.IsDropTarget = true;
        }
        if (_hoverArrow != arrow)
        {
            _hoverArrow = arrow;
            _boxHover.Stop();
            if (arrow is not null)
                _boxHover.Start();
        }
    }
}
