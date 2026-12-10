using System;
using System.Threading;
using NUnit.Framework;
using Smartstore.Core.DataExchange;
using Smartstore.Core.DataExchange.Import;

namespace Smartstore.Core.Tests.DataExchange;

[TestFixture]
public class ImportExecuteContextTests
{
    [Test]
    public void SuppliedDataSourceAndCancellationArePreserved()
    {
        var table = new LightweightDataTable([], []);
        using var cancellation = new CancellationTokenSource();
        var context = new ImportExecuteContext("Import {0}/{1}", table, cancellation.Token);

        Assert.That(context.DataTable, Is.SameAs(table));
        cancellation.Cancel();
        Assert.That(context.CancelToken.IsCancellationRequested, Is.True);
        Assert.That(context.Abort, Is.EqualTo(DataExchangeAbortion.Hard));
    }

    [Test]
    public void ContextCreatedFromSegmenterSharesTheRowsDataSourceAndMappings()
    {
        var table = new LightweightDataTable([new LightweightDataColumn("Amount", typeof(decimal))], [[12.50m]]);
        var map = new ColumnMap();
        map.AddMapping("Price", "Amount");
        var segmenter = new ImportDataSegmenter(table, map);
        using var cancellation = new CancellationTokenSource();

        var context = segmenter.CreateExecuteContext(null, cancellation.Token);

        Assert.That(context.DataTable, Is.SameAs(table));
        Assert.That(context.ColumnMap, Is.SameAs(map));
        Assert.That(context.DataSegmenter, Is.SameAs(segmenter));
        Assert.That(context.DataSegmenter.HasColumn("Price"), Is.True);
        Assert.That(context.DataSegmenter.HasColumn("Missing"), Is.False);
        Assert.That(context.DataSegmenter.CurrentSegment, Is.Zero);
        Assert.That(context.CancelToken, Is.EqualTo(cancellation.Token));
    }

    [Test]
    public void ExplicitDataSourceCannotBeNull()
    {
        Assert.Throws<ArgumentNullException>(() => new ImportExecuteContext(null, null, default));
    }
}
