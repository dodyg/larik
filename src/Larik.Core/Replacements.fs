/// Text changes against an identified base: ordered UTF-16 replacements.
module internal Larik.Core.Replacements

open System
open System.Collections.Generic
open System.Globalization
open System.Security.Cryptography
open System.Text
open Larik.Contracts

let digest (bytes: byte array) = Convert.ToHexStringLower(SHA256.HashData bytes)

let textDigest (text: string) = digest (Encoding.UTF8.GetBytes text)

let private splitsPair (text: string) (index: int) =
    index > 0
    && index < text.Length
    && Char.IsLowSurrogate text[index]
    && Char.IsHighSurrogate text[index - 1]

/// Applies each replacement to the result of the one before. None when one does not fit its base.
///
/// Only surrogate pairs are checked here. Grapheme rules follow the Unicode version of the runtime,
/// so they are applied when a change is made and not again when it is replayed years later.
let tryApply (source: string) (replacements: IReadOnlyList<TextReplacement>) : string option =
    let mutable text = source
    let mutable fits = not (isNull (box replacements)) && replacements.Count > 0
    let mutable index = 0

    while fits && index < replacements.Count do
        let change = replacements[index]
        let start = change.Start
        let finish = int64 start + int64 change.Removed.Length

        if
            start >= 0
            && finish <= int64 text.Length
            && not (splitsPair text start)
            && not (splitsPair text (int finish))
            && String.CompareOrdinal(text, start, change.Removed, 0, change.Removed.Length) = 0
        then
            text <- String.Concat(text.AsSpan(0, start), change.Inserted.AsSpan(), text.AsSpan(int finish))
        else
            fits <- false

        index <- index + 1

    if fits then Some text else None

/// The one replacement that turns source into next, with both ends on grapheme boundaries of both
/// texts. None when storing next in full is no larger.
let tryDiff (source: string) (next: string) : TextReplacement option =
    let shortest = min source.Length next.Length
    let mutable prefix = 0

    while prefix < shortest && source[prefix] = next[prefix] do
        prefix <- prefix + 1

    let mutable suffix = 0

    while suffix < shortest - prefix && source[source.Length - 1 - suffix] = next[next.Length - 1 - suffix] do
        suffix <- suffix + 1

    let isLarge () =
        (source.Length - prefix - suffix) + (next.Length - prefix - suffix) >= next.Length

    if isLarge () then
        None
    else
        let oldStarts = StringInfo.ParseCombiningCharacters source
        let newStarts = StringInfo.ParseCombiningCharacters next

        let isBoundary (starts: int array) (length: int) (index: int) =
            index = length || Array.BinarySearch(starts, index) >= 0

        while prefix > 0
              && not (isBoundary oldStarts source.Length prefix && isBoundary newStarts next.Length prefix) do
            prefix <- prefix - 1

        while suffix > 0
              && not (
                  isBoundary oldStarts source.Length (source.Length - suffix)
                  && isBoundary newStarts next.Length (next.Length - suffix)
              ) do
            suffix <- suffix - 1

        if isLarge () then
            None
        else
            Some(
                TextReplacement(
                    prefix,
                    source.Substring(prefix, source.Length - prefix - suffix),
                    next.Substring(prefix, next.Length - prefix - suffix)
                )
            )
