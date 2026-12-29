using System.Buffers;
using OpenSSH_GUI.Core.Lib.Misc;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests.Core.Lib.Misc;

public sealed class ReactiveBufferWriterTests
{
    [Fact]
    public void Write_RaisesPropertyChanged()
    {
        var writer = new ReactiveBufferWriter<byte>();
        var changed = new List<string?>();
        writer.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        writer.Write("hunter2"u8);

        changed.ShouldContain(nameof(ReactiveBufferWriter<byte>.WrittenCount));
        changed.ShouldContain(nameof(ReactiveBufferWriter<byte>.WrittenMemory));
    }

    [Fact]
    public void Clear_RaisesPropertyChangingBeforeTheChange()
    {
        var writer = new ReactiveBufferWriter<byte>();
        writer.Write("hunter2"u8);
        var countBeforeChange = -1;
        writer.PropertyChanging += (_, _) => countBeforeChange = writer.WrittenCount;

        writer.Clear();

        countBeforeChange.ShouldBe(7);
        writer.WrittenCount.ShouldBe(0);
    }
}
