using NetVanguard.Core.Storage;

namespace NetVanguard.Tests;

public sealed class DataFolderTests : IDisposable
{
    private readonly string _temporary = Directory.CreateTempSubdirectory("net-vanguard-data-").FullName;
    private readonly DataFolder _old;
    private readonly DataFolder _new;

    public DataFolderTests()
    {
        _old = new DataFolder(Path.Combine(_temporary, "old"), IsPortable: false);
        _new = DataFolder.Inside(Path.Combine(_temporary, "new"));
        Write(_old.Database, "stats.db", "history");
        Write(_old.Logs, "app.jsonl", "log");
    }

    [Fact]
    public void A_portable_copy_keeps_its_data_beside_the_program()
    {
        File.WriteAllText(Path.Combine(_temporary, "portable.txt"), string.Empty);

        var folder = DataFolder.Find(Path.Combine(_temporary, "app") + @"\", chosenRoot: @"D:\Elsewhere");

        Assert.Equal(new DataFolder(_temporary, IsPortable: true), folder);
    }

    [Theory]
    [InlineData(@"D:\Elsewhere")]
    [InlineData(null)]
    public void An_installed_copy_uses_the_chosen_folder_or_the_default(string? chosenRoot) =>
        Assert.Equal(new DataFolder(chosenRoot ?? DataFolder.DefaultRoot, IsPortable: false), DataFolder.Find(_temporary, chosenRoot));

    [Theory]
    [InlineData(@"D:\", @"D:\NetVanguard")]
    [InlineData(@"D:\Stuff", @"D:\Stuff\NetVanguard")]
    [InlineData(@"D:\netvanguard\", @"D:\netvanguard")]
    public void A_chosen_folder_gets_its_own_subfolder(string chosen, string root) => Assert.Equal(root, DataFolder.Inside(chosen).Root);

    [Fact]
    public void Moving_takes_everything_along_and_can_be_reversed()
    {
        bool saved = false;

        Assert.True(DataMove.Run(_old, _new, () => saved = true));

        Assert.True(saved);
        Assert.Equal("history", File.ReadAllText(Path.Combine(_new.Database, "stats.db")));
        Assert.Equal("log", File.ReadAllText(Path.Combine(_new.Logs, "app.jsonl")));
        Assert.False(Directory.Exists(_old.Root));
        Assert.True(DataMove.Run(_new, _old, () => { }));
    }

    [Fact]
    public void Other_files_in_the_old_folder_stay()
    {
        Write(_old.Root, "notes.txt", "mine");

        Assert.True(DataMove.Run(_old, _new, () => { }));

        Assert.Equal([Path.Combine(_old.Root, "notes.txt")], Directory.GetFileSystemEntries(_old.Root));
    }

    [Fact]
    public void A_failed_move_leaves_the_old_folder_complete_and_can_be_tried_again()
    {
        using (File.Open(Path.Combine(_old.Logs, "app.jsonl"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(() => DataMove.Run(_old, _new, () => { }));
        Assert.Throws<UnauthorizedAccessException>(() => DataMove.Run(_old, _new, () => throw new UnauthorizedAccessException()));

        Assert.True(File.Exists(Path.Combine(_old.Database, "stats.db")));
        Assert.Null(DataMove.FindProblem(_old, _new));
    }

    [Fact]
    public void Folders_that_are_in_use_or_on_the_network_are_refused()
    {
        Write(_new.Root, "notes.txt", "mine");

        Assert.NotNull(DataMove.FindProblem(_old, _new));
        Assert.NotNull(DataMove.FindProblem(_old, _old));
        Assert.NotNull(DataMove.FindProblem(_old, DataFolder.Inside(@"\\server\share")));
    }

    public void Dispose() => Directory.Delete(_temporary, recursive: true);

    private static void Write(string folder, string name, string text)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), text);
    }
}
