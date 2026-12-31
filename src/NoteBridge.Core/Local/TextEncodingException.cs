using NoteBridge.Core.Resources;

namespace NoteBridge.Core.Local;

/// <summary>
/// ファイルの文字コードに対応していない (UTF-8、BOM 付きの UTF-16、Shift_JIS のどれとしても正しく読めない)。
/// 読み書きの途中で起きたときに、使用中のファイルと同じに「次の同期に回す」扱いになるよう、IOException にする。
/// </summary>
public sealed class TextEncodingException(Exception? innerException = null)
    : IOException(Strings.LocalFileEncodingUnsupported, innerException);
