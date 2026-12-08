using System.Text;
using MimeKit;
using NoteBridge.Core.Notes;

namespace NoteBridge.Core.Tests;

public class NoteMessageTests
{
    // docs/note-format.md の実データ (アドレスと表示名は置き換えてある)
    private const string IPhoneNote = """
        Content-Type: text/html;
        	charset=utf-8
        Content-Transfer-Encoding: quoted-printable
        From: =?utf-8?B?6KGo56S65ZCN?= <someone@gmail.com>
        X-Uniform-Type-Identifier: com.apple.mail-note
        Mime-Version: 1.0 (iOS/27.2.1 \(24B156\) dataaccessd/1.0)
        Date: Tue, 08 Dec 2026 13:19:21 +0900
        X-Mail-Created-Date: Tue, 08 Dec 2026 13:18:52 +0900
        Subject: =?utf-8?B?44OG44K544OI6KSH5pWw6KGM?=
        X-Universally-Unique-Identifier: 75BBB182-8729-4E81-A4AB-56E085E11620
        Message-Id: <C491A7A8-5B72-4599-9B79-4BE7D06FB50A@gmail.com>

        <html><head></head><body style=3D"overflow-wrap: break-word; -webkit-nbsp-mo=
        de: space; line-break: after-white-space;">=E3=83=86=E3=82=B9=E3=83=88=E8=A4=
        =87=E6=95=B0=E8=A1=8C<div>2=E8=A1=8C=E7=9B=AE</div><div><br></div><div>4=E8=A1=
        =8C=E7=9B=AE</div></body></html>=
        """;

    private const string NewNote = """
        Content-Type: text/html;
        	charset=utf-8
        Content-Transfer-Encoding: 7bit
        From: someone@gmail.com
        X-Uniform-Type-Identifier: com.apple.mail-note
        Mime-Version: 1.0 (iOS/27.2.1 \(24B156\) dataaccessd/1.0)
        Date: Tue, 08 Dec 2026 13:39:44 +0900
        X-Mail-Created-Date: Tue, 08 Dec 2026 13:39:44 +0900
        Subject: New Note
        X-Universally-Unique-Identifier: F9CACD5A-5BCB-4824-B750-5692CBDF8917
        Message-Id: <00000000-0000-0000-0000-000000000000@gmail.com>

        """;

    private const string ImageNote = """
        Content-Type: multipart/related;
        	type="text/html";
        	boundary=Apple-Mail-A3535773-4266-4037-AA3B-D97E7DD68790
        Content-Transfer-Encoding: 7bit
        From: someone@gmail.com
        X-Uniform-Type-Identifier: com.apple.mail-note
        Mime-Version: 1.0 (iOS/27.2.1 \(24B156\) dataaccessd/1.0)
        Date: Tue, 08 Dec 2026 13:24:33 +0900
        X-Mail-Created-Date: Tue, 08 Dec 2026 13:22:51 +0900
        Subject: =?utf-8?B?44OG44K544OI55S75YOP?=
        X-Universally-Unique-Identifier: 3313F5E4-3E78-42B5-A9D5-233CDA9FA414
        Message-Id: <16DA049A-AE49-4F34-BD4D-D26DB2142E2E@gmail.com>


        --Apple-Mail-A3535773-4266-4037-AA3B-D97E7DD68790
        Content-Type: text/html;
        	charset=utf-8
        Content-Transfer-Encoding: quoted-printable

        <html><head></head><body style=3D"overflow-wrap: break-word; -webkit-nbsp-mo=
        de: space; line-break: after-white-space;">=E3=83=86=E3=82=B9=E3=83=88=E7=94=
        =BB=E5=83=8F<div><object type=3D"application/x-apple-msg-attachment" data=3D=
        "cid:C281BADB-26C7-4249-8DD0-B954AC8C251D@mobilenotes.apple.com"></object><b=
        r></div></body></html>=

        --Apple-Mail-A3535773-4266-4037-AA3B-D97E7DD68790
        Content-Type: image/jpeg;
        	name=image.jpeg;
        	x-apple-part-url="C281BADB-26C7-4249-8DD0-B954AC8C251D@mobilenotes.apple.com"
        Content-Disposition: inline;
        	filename=image.jpeg
        Content-Transfer-Encoding: base64
        Content-Id: <C281BADB-26C7-4249-8DD0-B954AC8C251D@mobilenotes.apple.com>

        /9j/4AAQSkZJRgABAQAAAQABAAD/2Q==
        --Apple-Mail-A3535773-4266-4037-AA3B-D97E7DD68790--
        """;

    /// <summary>実データと同じく、行末を CRLF にし、最後も CRLF で終える</summary>
    private static MimeMessage Load(string eml) =>
        MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(eml.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n")));

    [Fact]
    public void iPhoneのメモを読める()
    {
        var note = NoteMessage.Parse(Load(IPhoneNote));

        note.Uuid.Should().Be("75BBB182-8729-4E81-A4AB-56E085E11620");
        note.Text.Should().Be("テスト複数行\n2行目\n\n4行目");
        note.Title.Should().Be("テスト複数行");
        note.IsReadOnly.Should().BeFalse();
        note.CreatedAt.Should().Be(new DateTimeOffset(2026, 12, 8, 13, 18, 52, TimeSpan.FromHours(9)));
        note.ModifiedAt.Should().Be(new DateTimeOffset(2026, 12, 8, 13, 19, 21, TimeSpan.FromHours(9)));
    }

    [Fact]
    public void 作った直後の空のメモは本文が空になる()
    {
        var note = NoteMessage.Parse(Load(NewNote));

        note.Text.Should().BeEmpty();
        note.IsReadOnly.Should().BeFalse();
    }

    [Fact]
    public void 画像入りのメモは読み取り専用になる()
    {
        var note = NoteMessage.Parse(Load(ImageNote));

        // 画像の行は空行になり、末尾の空行は正規化で除かれる
        note.Text.Should().Be("テスト画像");
        note.IsReadOnly.Should().BeTrue();
    }

    [Fact]
    public void メモでないメッセージは見分けられる()
    {
        var mail = new MimeMessage { Subject = "普通のメール", Body = new TextPart("plain") { Text = "本文" } };

        NoteMessage.IsNote(mail).Should().BeFalse();
        NoteMessage.IsNote(Load(IPhoneNote)).Should().BeTrue();
        FluentActions.Invoking(() => NoteMessage.Parse(mail)).Should().Throw<FormatException>();
    }

    [Fact]
    public void iPhoneと同じヘッダーと本文のメモを作る()
    {
        var created = new DateTimeOffset(2026, 12, 8, 13, 0, 0, TimeSpan.FromHours(9));
        var modified = created.AddMinutes(5);

        var message = NoteMessage.Build("75bbb182-8729-4e81-a4ab-56e085e11620", "タイトル\n<本文> & \"記号\" 😀\n", created, modified, "someone@gmail.com");

        message.Headers[NoteMessage.TypeHeader].Should().Be("com.apple.mail-note");
        message.Headers[NoteMessage.UuidHeader].Should().Be("75BBB182-8729-4E81-A4AB-56E085E11620");
        message.Headers[NoteMessage.CreatedDateHeader].Should().Be("Tue, 08 Dec 2026 13:00:00 +0900");
        message.Date.Should().Be(modified);
        message.Subject.Should().Be("タイトル");
        message.From.Mailboxes.Single().Address.Should().Be("someone@gmail.com");
        message.MessageId.Should().EndWith("@gmail.com");
        var body = message.Body.Should().BeOfType<TextPart>().Subject;
        body.IsHtml.Should().BeTrue();
        body.ContentType.Charset.Should().BeEquivalentTo("utf-8");
        body.ContentTransferEncoding.Should().Be(ContentEncoding.QuotedPrintable);
    }

    [Fact]
    public void 作ったメモを書き出して読み直すと同じ内容になる()
    {
        var text = "タイトル\n2行目\n\n<記号> & \"引用\"  空白 😀\n\tタブ";
        var message = NoteMessage.Build(Guid.NewGuid().ToString(), text, DateTimeOffset.Now, DateTimeOffset.Now, "someone@gmail.com");
        using var stream = new MemoryStream();
        message.WriteTo(stream);
        stream.Position = 0;

        var note = NoteMessage.Parse(MimeMessage.Load(stream));

        note.Text.Should().Be(text);
        note.IsReadOnly.Should().BeFalse();
    }

    [Theory]
    [InlineData("タイトル\n本文", "タイトル")]
    [InlineData("\n  \nタイトル\n本文", "タイトル")]
    [InlineData("", "")]
    public void タイトルは空白だけでない最初の行で_iPhoneのSubjectと同じにする(string text, string title)
    {
        NoteMessage.TitleOf(text).Should().Be(title);
        NoteMessage.Build(Guid.NewGuid().ToString(), text, DateTimeOffset.Now, DateTimeOffset.Now, "someone@gmail.com").Subject.Should().Be(title);
    }

    [Fact]
    public void 一行目は空でもそのまま返す()
    {
        NoteMessage.FirstLineOf("\nタイトル").Should().BeEmpty();
        NoteMessage.FirstLineOf("タイトル\r\n本文").Should().Be("タイトル");
    }
}
