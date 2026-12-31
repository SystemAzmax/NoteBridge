using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace NoteBridge.App.Views
{
    /// <summary>
    /// 子をすべて、一番大きい子と同じ大きさにして左から並べるパネル。
    /// 幅が足りなければ、子を縮めずに列の数を減らして次の段に送ります。
    /// </summary>
    /// <remarks>
    /// 言語や画面の幅が変わっても、ボタンの文字が切れないようにするためのパネルです。
    /// </remarks>
    public sealed partial class UniformWrapPanel : Panel
    {
        /// <summary>列の数の上限。</summary>
        public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(
            nameof(MaxColumns),
            typeof(int),
            typeof(UniformWrapPanel),
            new PropertyMetadata(int.MaxValue, OnLayoutPropertyChanged));

        /// <summary>子と子の間隔（横と縦で同じ）。端には付けません。</summary>
        public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
            nameof(Spacing),
            typeof(double),
            typeof(UniformWrapPanel),
            new PropertyMetadata(0d, OnLayoutPropertyChanged));

        /// <summary>列の数を決めるときに、足りなくても収まるとみなす幅。小数の誤差で列が減るのを防ぎます。</summary>
        private const double WIDTH_TOLERANCE = 0.01;

        // 大きさを決めたときの値を、並べるときにも使う（計算し直すと、小数の誤差で列の数が変わることがあるため）
        private Size _cell;
        private int _columns = 1;

        /// <summary>列の数の上限（1 以上）を取得または設定します。</summary>
        public int MaxColumns
        {
            get => (int)GetValue(MaxColumnsProperty);
            set => SetValue(MaxColumnsProperty, value);
        }

        /// <summary>子と子の間隔（0 以上）を取得または設定します。</summary>
        public double Spacing
        {
            get => (double)GetValue(SpacingProperty);
            set => SetValue(SpacingProperty, value);
        }

        /// <inheritdoc />
        protected override Size MeasureOverride(Size availableSize)
        {
            var children = GetVisibleChildren();
            if (children.Count == 0)
            {
                return default;
            }

            // 1 列でも収まらない幅のときだけ、その幅に縮める
            var constraint = new Size(availableSize.Width, double.PositiveInfinity);
            foreach (var child in children)
            {
                child.Measure(constraint);
            }

            _cell = new Size(children.Max(c => c.DesiredSize.Width), children.Max(c => c.DesiredSize.Height));
            var maxColumns = Math.Min(MaxColumns, children.Count);
            var pitch = _cell.Width + Spacing;
            _columns = pitch > 0
                ? (int)Math.Clamp(
                    Math.Floor((availableSize.Width + Spacing + WIDTH_TOLERANCE) / pitch),
                    1,
                    maxColumns)
                : maxColumns; // 子の幅も間隔も 0 のとき。0 で割ると列の数が決まらない

            var rows = (children.Count + _columns - 1) / _columns;
            return new Size(
                (_columns * _cell.Width) + ((_columns - 1) * Spacing),
                (rows * _cell.Height) + ((rows - 1) * Spacing));
        }

        /// <inheritdoc />
        protected override Size ArrangeOverride(Size finalSize)
        {
            var children = GetVisibleChildren();
            for (var i = 0; i < children.Count; i++)
            {
                children[i].Arrange(new Rect(
                    new Point(
                        (i % _columns) * (_cell.Width + Spacing),
                        (i / _columns) * (_cell.Height + Spacing)),
                    _cell));
            }

            return finalSize;
        }

        /// <summary>場所を取る子（Collapsed ではないもの）を取得します。</summary>
        /// <returns>場所を取る子の一覧。</returns>
        private List<UIElement> GetVisibleChildren() =>
            [.. Children.Where(c => c.Visibility != Visibility.Collapsed)];

        /// <summary>列の数の上限か間隔が変わったときに、並べ直します。</summary>
        /// <param name="d">値が変わったパネル。</param>
        /// <param name="e">イベント引数。</param>
        private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
            ((UniformWrapPanel)d).InvalidateMeasure();
    }
}
