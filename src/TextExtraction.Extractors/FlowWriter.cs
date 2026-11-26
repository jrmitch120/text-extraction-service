using System.Text;

namespace TextExtraction.Extractors;

/// <summary>Counts collected characters against the extraction limit.</summary>
internal sealed class CharBudget(int max)
{
    private long _spent;

    public bool Exhausted => _spent > max;

    /// <summary>Characters still to spend before the limit is passed.</summary>
    public long Remaining => Math.Max(0, max - _spent);

    public void Spend(int chars) => _spent += chars;
}

/// <summary>
/// Lays Word and PowerPoint content out as text: a newline after each paragraph and table row, a tab between
/// the cells of a row. Paragraphs inside a cell are joined with a space so a row stays on one
/// line, and a nested table's cells are flattened into the row that contains it.
/// </summary>
internal sealed class FlowWriter
{
    private readonly StringBuilder _sb = new();
    private int _tableDepth;
    private bool _rowHasCell;
    private bool _pendingSpace;

    public int Length => _sb.Length;

    public void Text(string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        if (_pendingSpace && _sb.Length > 0 && _sb[^1] is not (' ' or '\t' or '\n'))
        {
            _sb.Append(' ');
        }

        _pendingSpace = false;
        _sb.Append(text);
    }

    public void Tab()
    {
        _pendingSpace = false;
        _sb.Append('\t');
    }

    public void NewLine()
    {
        _pendingSpace = false;
        _sb.Append('\n');
    }

    public void EndParagraph()
    {
        if (_tableDepth > 0)
        {
            _pendingSpace = true;
        }
        else
        {
            NewLine();
        }
    }

    public void StartTable() => _tableDepth++;

    public void EndTable() => _tableDepth = Math.Max(0, _tableDepth - 1);

    public void StartRow()
    {
        if (_tableDepth <= 1)
        {
            _rowHasCell = false;
        }
    }

    public void StartCell()
    {
        if (_tableDepth <= 1)
        {
            if (_rowHasCell)
            {
                Tab();
            }

            _rowHasCell = true;
        }
        else if (_sb.Length > 0 && _sb[^1] is not ('\t' or '\n'))
        {
            // A nested table's cell joins the outer row.
            Tab();
        }

        _pendingSpace = false;
    }

    public void EndRow()
    {
        if (_tableDepth <= 1)
        {
            NewLine();
        }
    }

    public void StartTextBox()
    {
        if (_tableDepth > 0)
        {
            _pendingSpace = true;
        }
        else if (_sb.Length > 0 && _sb[^1] != '\n')
        {
            NewLine();
        }
    }

    public override string ToString() => _sb.ToString();
}
