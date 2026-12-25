/// The read-only query language of research notes: one source, comparisons, an order and columns.
/// It is parsed here and nowhere turned into SQL or script.
namespace Larik.Core

open System
open System.Globalization
open System.Text
open Larik.Contracts

module private Grammar =
    type Token = { Text: string; Quoted: bool; Line: int }

    let fields = [ "title"; "status"; "wordCount"; "target" ]

    let numeric field = field = "wordCount" || field = "target"

    exception Invalid of string * int

    let tokens (text: string) =
        let found = Collections.Generic.List<Token>()
        let mutable i = 0
        let mutable line = 1

        let add (value: string) quoted = found.Add { Text = value; Quoted = quoted; Line = line }

        while i < text.Length do
            let c = text[i]

            if c = '\n' then
                line <- line + 1
                i <- i + 1
            elif Char.IsWhiteSpace c then
                i <- i + 1
            elif c = '"' then
                let finish = text.IndexOf('"', i + 1)

                if finish < 0 then raise (Invalid("The text is not closed.", line))
                add (text.Substring(i + 1, finish - i - 1)) true
                i <- finish + 1
            elif Char.IsLetterOrDigit c then
                let from = i

                while i < text.Length && Char.IsLetterOrDigit text[i] do
                    i <- i + 1

                add (text.Substring(from, i - from)) false
            elif (c = '!' || c = '<' || c = '>') && i + 1 < text.Length && text[i + 1] = '=' then
                add (text.Substring(i, 2)) false
                i <- i + 2
            elif c = '=' || c = '<' || c = '>' || c = ',' then
                add (string c) false
                i <- i + 1
            else
                raise (Invalid("Unexpected character " + string c + ".", line))

        List.ofSeq found

    type Condition = { Field: string; Compare: string; Value: string; Number: int }

    type Query =
        { Where: Condition list
          Order: (string * bool) list
          Select: string list }

    let private is (word: string) (token: Token) =
        not token.Quoted && String.Equals(token.Text, word, StringComparison.OrdinalIgnoreCase)

    let private field (rest: Token list) (line: int) =
        match rest with
        | token :: after ->
            match fields |> List.tryFind (fun name -> is name token) with
            | Some name -> name, after
            | None -> raise (Invalid("There is no field " + token.Text + ".", token.Line))
        | [] -> raise (Invalid("A field is missing.", line))

    let private expect (word: string) (rest: Token list) (line: int) =
        match rest with
        | token :: after when is word token -> after
        | token :: _ -> raise (Invalid("Expected " + word + " before " + token.Text + ".", token.Line))
        | [] -> raise (Invalid("Expected " + word + ".", line))

    let parse (text: string) =
        let all = tokens text
        let line = match List.tryLast all with Some last -> last.Line | None -> 1
        let rest = expect "manuscript" (expect "FROM" all 1) line

        let condition rest =
            let name, rest = field rest line

            match rest with
            | comparison :: value :: after when
                not comparison.Quoted
                && List.contains (comparison.Text.ToLowerInvariant()) [ "="; "!="; "<"; ">"; "<="; ">="; "contains" ]
                ->
                let compare = comparison.Text.ToLowerInvariant()
                let mutable number = 0

                if numeric name then
                    if compare = "contains" || not (Int32.TryParse(value.Text, NumberStyles.None, CultureInfo.InvariantCulture, &number)) then
                        raise (Invalid(name + " is compared with a number.", value.Line))
                elif not value.Quoted then
                    raise (Invalid(name + " is compared with quoted text.", value.Line))

                { Field = name; Compare = compare; Value = value.Text; Number = number }, after
            | token :: _ -> raise (Invalid("The comparison is not understood.", token.Line))
            | [] -> raise (Invalid("The comparison is missing.", line))

        let rec conditions found rest =
            if List.length found >= 16 then raise (Invalid("There are too many conditions.", line))
            let next, rest = condition rest

            match rest with
            | token :: after when is "AND" token -> conditions (next :: found) after
            | _ -> List.rev (next :: found), rest

        let rec order found rest =
            if List.length found >= 4 then raise (Invalid("There are too many sort fields.", line))
            let name, rest = field rest line

            let descending, rest =
                match rest with
                | token :: after when is "DESC" token -> true, after
                | token :: after when is "ASC" token -> false, after
                | _ -> false, rest

            let found = (name, descending) :: found

            match rest with
            | token :: after when token.Text = "," -> order found after
            | _ -> List.rev found, rest

        let rec columns found rest =
            let name, rest = field rest line
            if List.contains name found then raise (Invalid(name + " is selected twice.", line))
            let found = name :: found

            match rest with
            | token :: after when token.Text = "," -> columns found after
            | token :: _ -> raise (Invalid("Nothing may follow the columns: " + token.Text + ".", token.Line))
            | [] -> List.rev found

        let where, rest =
            match rest with
            | token :: after when is "WHERE" token -> conditions [] after
            | _ -> [], rest

        let sorted, rest =
            match rest with
            | token :: after when is "ORDER" token -> order [] (expect "BY" after line)
            | _ -> [], rest

        { Where = where
          Order = sorted
          Select = columns [] (expect "SELECT" rest line) }

    let value (row: QueryRow) field =
        match field with
        | "title" -> row.Title
        | "status" -> row.Status
        | "wordCount" -> row.WordCount.ToString(CultureInfo.InvariantCulture)
        | _ -> row.Target.ToString(CultureInfo.InvariantCulture)

    let number (row: QueryRow) field = if field = "wordCount" then row.WordCount else row.Target

    let matches (row: QueryRow) (condition: Condition) =
        if numeric condition.Field then
            let order = compare (number row condition.Field) condition.Number

            match condition.Compare with
            | "=" -> order = 0
            | "!=" -> order <> 0
            | "<" -> order < 0
            | ">" -> order > 0
            | "<=" -> order <= 0
            | _ -> order >= 0
        else
            let text = value row condition.Field
            let order = String.Compare(text, condition.Value, StringComparison.OrdinalIgnoreCase)

            match condition.Compare with
            | "contains" -> text.Contains(condition.Value, StringComparison.OrdinalIgnoreCase)
            | "=" -> order = 0
            | "!=" -> order <> 0
            | "<" -> order < 0
            | ">" -> order > 0
            | "<=" -> order <= 0
            | _ -> order >= 0

[<AbstractClass; Sealed>]
type Queries private () =
    /// The most rows a table shows.
    static member RowLimit = 500

    /// Runs a query over rows the caller chose, which never include Trash or Research. Equal rows
    /// keep the order they were given in.
    static member Run(text: string, rows: System.Collections.Generic.IReadOnlyList<QueryRow>) : QueryTable =
        let failed (message: string) (line: int) = QueryTable([||], [||], [||], false, message, line)

        try
            if text.Length > 4000 then
                failed "The query is too long." 1
            else
                let query = Grammar.parse text

                let order (a: QueryRow) (b: QueryRow) =
                    query.Order
                    |> List.fold
                        (fun known (field, descending) ->
                            if known <> 0 then
                                known
                            else
                                let next =
                                    if Grammar.numeric field then
                                        compare (Grammar.number a field) (Grammar.number b field)
                                    else
                                        String.Compare(Grammar.value a field, Grammar.value b field, StringComparison.OrdinalIgnoreCase)

                                if descending then -next else next)
                        0

                let found =
                    [ for row in rows do
                          if query.Where |> List.forall (Grammar.matches row) then
                              yield row ]
                    |> List.sortWith order

                let shown = found |> List.truncate Queries.RowLimit

                QueryTable(
                    Array.ofList query.Select,
                    [| for row in shown ->
                           [| for field in query.Select -> Grammar.value row field |]
                           :> System.Collections.Generic.IReadOnlyList<string> |],
                    [| for row in shown -> row.NodeId |],
                    List.length found > Queries.RowLimit)
        with Grammar.Invalid(message, line) ->
            failed message line
