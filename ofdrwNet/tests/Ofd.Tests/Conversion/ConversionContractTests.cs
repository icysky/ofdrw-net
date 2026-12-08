using Ofd.Conversion;
using Xunit;

namespace Ofd.Tests.Conversion;

/// <summary>转换契约：预算、取消、路径校验、原子写出与结果诊断。</summary>
public class ConversionContractTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ofd-conv-" + Guid.NewGuid().ToString("N")[..8]);

    public ConversionContractTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }
        catch
        {
            // 忽略清理失败
        }
    }

    [Fact]
    public void Options_reject_non_positive_budgets()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ConversionContext(new ConversionOptions { MaxInputBytes = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ConversionContext(new ConversionOptions { MaxPages = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ConversionContext(new ConversionOptions { MaxOutputBytes = 0 }));
    }

    [Fact]
    public void Validate_input_rejects_missing_and_oversized_file()
    {
        using var context = new ConversionContext(new ConversionOptions { MaxInputBytes = 16 });

        var missing = Assert.Throws<ConversionRejectedException>(() =>
            context.ValidateInputFile(Path.Combine(_root, "missing.ofd")));
        Assert.Equal(ConversionDiagnosticCodes.InputNotFound, missing.Code);

        string oversized = Path.Combine(_root, "oversized.bin");
        File.WriteAllBytes(oversized, new byte[17]);
        var tooLarge = Assert.Throws<ConversionRejectedException>(() =>
            context.ValidateInputFile(oversized));
        Assert.Equal(ConversionDiagnosticCodes.InputTooLarge, tooLarge.Code);

        string exact = Path.Combine(_root, "exact.bin");
        File.WriteAllBytes(exact, new byte[16]);
        Assert.Equal(16, context.ValidateInputFile(exact).Length);
    }

    [Fact]
    public void Page_and_output_budgets_are_enforced_at_boundary()
    {
        using var context = new ConversionContext(new ConversionOptions { MaxPages = 5, MaxOutputBytes = 100 });

        var pages = Assert.Throws<ConversionRejectedException>(() => context.EnsurePageCount(6));
        Assert.Equal(ConversionDiagnosticCodes.PageLimitExceeded, pages.Code);

        var output = Assert.Throws<ConversionRejectedException>(() => context.EnsureOutputBytes(101));
        Assert.Equal(ConversionDiagnosticCodes.OutputTooLarge, output.Code);

        context.EnsurePageCount(5);
        context.EnsureOutputBytes(100);
    }

    [Fact]
    public void Cancellation_is_observed()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        using var context = new ConversionContext(cancellationToken: cts.Token);

        Assert.Throws<OperationCanceledException>(() => context.ThrowIfCancellationRequested());
    }

    [Fact]
    public void Validate_output_rejects_same_path_existing_file_and_missing_directory()
    {
        string input = Path.Combine(_root, "input.ofd");
        File.WriteAllText(input, "x");

        using var context = new ConversionContext();

        var same = Assert.Throws<ConversionRejectedException>(() =>
            context.ValidateOutputPath(input, input));
        Assert.Equal(ConversionDiagnosticCodes.OutputSameAsInput, same.Code);

        string existing = Path.Combine(_root, "existing.ofd");
        File.WriteAllText(existing, "x");
        var exists = Assert.Throws<ConversionRejectedException>(() =>
            context.ValidateOutputPath(existing));
        Assert.Equal(ConversionDiagnosticCodes.OutputExists, exists.Code);

        var missingDirectory = Assert.Throws<ConversionRejectedException>(() =>
            context.ValidateOutputPath(Path.Combine(_root, "missing", "out.ofd")));
        Assert.Equal(ConversionDiagnosticCodes.OutputDirectoryMissing, missingDirectory.Code);

        string fresh = Path.Combine(_root, "fresh.ofd");
        Assert.Equal(Path.GetFullPath(fresh), context.ValidateOutputPath(fresh));
    }

    [Fact]
    public void Atomic_write_keeps_original_when_writer_throws()
    {
        string output = Path.Combine(_root, "atomic.ofd");
        File.WriteAllText(output, "old");

        Assert.Throws<InvalidOperationException>(() =>
            AtomicFileWriter.Write(output, stream =>
            {
                stream.WriteByte(1);
                throw new InvalidOperationException("模拟写出失败");
            }, overwrite: true));

        Assert.Equal("old", File.ReadAllText(output));
        Assert.DoesNotContain(Directory.GetFiles(_root), path => path.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public void Atomic_write_replaces_only_with_overwrite()
    {
        string output = Path.Combine(_root, "atomic2.ofd");
        File.WriteAllText(output, "old");

        var rejected = Assert.Throws<ConversionRejectedException>(() =>
            AtomicFileWriter.Write(output, stream => stream.WriteByte(1), overwrite: false));
        Assert.Equal(ConversionDiagnosticCodes.OutputExists, rejected.Code);
        Assert.Equal("old", File.ReadAllText(output));

        long written = AtomicFileWriter.Write(output, stream => stream.Write(new byte[] { 1, 2, 3 }), overwrite: true);

        Assert.Equal(3L, written);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(output));
    }

    [Fact]
    public void Context_disposes_work_directory_and_collects_diagnostics()
    {
        var context = new ConversionContext();
        string workDirectory = context.EnsureWorkDirectory();
        Assert.True(Directory.Exists(workDirectory));

        context.AddInfo("STEP", "开始");
        context.AddWarning("FALLBACK", "已回退");

        var result = context.CreateResult(ConversionStatus.Succeeded, "out.ofd", 10);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Diagnostics.Count);
        Assert.Single(result.Warnings);
        Assert.Equal(10L, result.OutputBytes);

        context.Dispose();

        Assert.False(Directory.Exists(workDirectory));
        Assert.Throws<ObjectDisposedException>(() => context.EnsureWorkDirectory());
    }

    [Fact]
    public void Work_directory_can_be_rooted_in_custom_location()
    {
        string customRoot = Path.Combine(_root, "work");
        Directory.CreateDirectory(customRoot);

        using var context = new ConversionContext(new ConversionOptions { WorkDirectory = customRoot });
        string workDirectory = context.EnsureWorkDirectory();

        Assert.StartsWith(Path.GetFullPath(customRoot), Path.GetFullPath(workDirectory), StringComparison.OrdinalIgnoreCase);
        Assert.True(Directory.Exists(workDirectory));
    }
}
