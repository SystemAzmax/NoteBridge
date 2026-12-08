using FluentAssertions;
using NoteBridge.Core.Notes;

namespace NoteBridge.Core.Tests;

/// <summary>メモのフォルダーを作るときの名前の確かめ (IMAP に接続しない部分)</summary>
public sealed class ImapFoldersTests
{
    [Theory]
    [InlineData("Windows")]
    [InlineData("  仕事のメモ  ")]
    [InlineData("Notes/Windows")]
    [InlineData("notes/Windows")]
    public void ValidateNewFolderName_AcceptsName(string name)
    {
        ImapFolders.ValidateNewFolderName(name).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Notes/")]
    [InlineData("Notes/  ")]
    public void ValidateNewFolderName_RejectsEmptyName(string? name)
    {
        ImapFolders.ValidateNewFolderName(name).Should().Be("フォルダーの名前を入力してください。");
    }

    [Theory]
    [InlineData("Work/Daily")]
    [InlineData("Notes/Work/Daily")]
    [InlineData("Tab\tName")]
    public void ValidateNewFolderName_RejectsSeparatorAndControlCharacters(string name)
    {
        ImapFolders.ValidateNewFolderName(name).Should().Be("フォルダーの名前に「/」や制御文字は使えません。");
    }

    [Theory]
    [InlineData("INBOX", false)]
    [InlineData("[Gmail]/ゴミ箱", false)]
    [InlineData("Notes/Windows", true)]
    public void IsSyncable_ExcludesInboxAndGmailFolders(string name, bool expected)
    {
        ImapFolders.IsSyncable(name).Should().Be(expected);
    }
}
