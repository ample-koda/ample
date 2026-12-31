# 03 Syntax

The grammar below is the same text as `../../spec/grammar.ebnf` (a test compares them). It describes the **structure**; the meaning of block types, parameters and ports comes from the template data ([05](05-blocks-and-templates.md)).

```ebnf
(* AMPLE source grammar, spec version 4.0 (provisional). One statement per line; blocks span lines.
   Notation: ISO-style EBNF; "..." terminals; [ ] optional; { } repetition; ( | ) choice; (* *) comment.
   The prose in docs/language/03-syntax.md contains the same grammar; validate-spec checks they are equal. *)

file        = { line } ;
line        = blank | comment | composition | timeline | features | settings | lint | layout | view | use | helper-decl | type-decl | const-decl | error-declaration | component | import-line | block ;   (* the declarations after use: at the start of a line, see below *)
blank       = eol ;
comment     = "#" , { any-char } , eol ;
ignore      = "#" , "ample-ignore" , rule-code , { [ "," ] , rule-code } , eol ;
check       = "#" , "ample-check:" , ( "disable" | "enable" | "disable-line" | "disable-next-line" ) , rule-code , { "," , rule-code } , [ "--" , { any-char } ] , eol ;

composition = ( "composition" | "project" ) , string , "{" , { setting } , "}" , eol ;   (* "project" is the old word: still read, with AMP1117 *)
setting     = "ample" , integer | "tempo" , number | "meter" , integer , "/" , integer | "master-seed" , integer | "takes" , "float" | "strict" , ( "on" | "off" ) | later ;   (* any order; tempo and master-seed once each, ample and meter at most once *)
later       = "tempo" , number , "at" , integer , [ ":" , ( number | integer , "/" , integer ) ] , [ "over" , integer ]
            | "meter" , integer , "/" , integer , "at" , integer ;   (* from ample 4: any number of them; a bar from 1, a quarter note in it from 1, bars on the way *)
timeline    = "timeline" , "{" , eol , { later , eol | comment | blank } , "}" , eol ;   (* the same entries, one on a line; not with later entries on the composition line *)
features    = "features" , "{" , { feature-pair } , "}" , eol ;
feature-pair = module , ( "on" | "off" ) | "assist" , assist-level ;
module      = "quality" | "credits" | "signing" | "secrets" | "lyrics" | "git-mirror" ;
assist-level = "off" | "diff" | "button" | "auto" ;
settings    = "settings" , "{" , { setting-pair } , "}" , eol ;
setting-pair = identifier , "." , identifier , whitespace , ( string | setting-atom ) ;
setting-atom = { any-char-except-space-or-brace } ;
lint        = "lint" , "{" , { rule-code , level } , "}" , eol ;
level       = "off" | "info" | "warning" | "error" ;
rule-code   = "L" , digit , digit , digit ;
layout      = "layout" , name , integer , integer , eol ;

view        = "view" , "{" , eol , { view-line } , "}" , eol ;   (* what the editors remember besides the sound; the song does not depend on it *)
view-line   = blank | comment | view-group | view-size | view-pin | view-section | view-marker | view-line-name | view-order
            | view-track | view-place | view-colour ;
view-group  = "group" , name , "{" , eol , { blank | comment | identifier , value-text , eol } , "}" , eol ;   (* title, member, x, y, label and other fields of the group *)
view-size   = "size" , name , number , eol ;
view-pin    = "pin" , name , eol ;
view-section = "section" , string , "at" , integer , "for" , integer , eol ;   (* bars 1 to 256, no two overlap *)
view-marker = "marker" , string , "at" , integer , eol ;   (* bar 1 to 99999 *)
view-line-name = "line" , name , string , eol ;   (* a name for the line that holds this block *)
view-order  = "order" , name , { name } , eol ;   (* the order of the lines, by one block of each *)
view-track  = "track" , integer , string , eol ;   (* the name of a free track of the Playlist, 1 to 500 *)
view-place  = "on" , integer , name , [ number ] , eol ;   (* the track of the clip of this block that starts at this bar; without a bar all its other clips *)
view-colour = "color" , name , name , value-text , eol ;   (* the colour of a voice of a drums block: block, voice, a colour of tint *)

use         = "use" , module-ref , "as" , name , ( "{" , eol , { use-line } , "}" | one-line-body ) , eol ;
module-ref  = ( identifier , { "/" , identifier } | string ) , [ "@" , version ] ;
use-line    = blank | comment | parameter | from ;

block       = block-header , ( "{" , eol , { block-line } , "}" | one-line-body ) , eol ;
one-line-body = "{" , [ setting , { ( ";" | two-spaces ) , setting } , [ ";" ] ] , "}" ;   (* a setting is a parameter, a from or a section, without its eol *)
block-header = block-type , name , [ pinned-version ] , [ placement ] , { flag } , [ freeze ] ;
block-type  = identifier | component-ref ;   (* a component instance is a block whose type is a component name; its version stands behind the name: alex.notes.up lead pinned@1.2 { ... } *)
component-ref = identifier , { "." , identifier } ;
pinned-version = "pinned" , "@" , version ;
version     = digit-run , { "." , digit-run } ;
placement   = "at" , part , { "," , part } ;
part        = integer , "for" , ( integer | "auto" ) , [ "as" , name ] ;
flag        = "bake" | "lock" | "refresh" | "disabled" ;
freeze      = "freeze" , ( "seeds" | "plan" ) ;
block-line  = blank | comment | parameter | from | expanded-midi-notes | notes-expression | random-stream | embedded-sequence | source-body | drum-pattern ;
expanded-midi-notes = "notes" , "{" , eol , { comment | midi-note | note-line } , "}" , eol ;
notes-expression = "notes" , expression , eol , { { blank | comment } , "|>" , pipe-stage , eol } ;   (* a note pipeline: docs/language/12-note-pipelines.md; a pipe line continues the expression, so do braces and parentheses that are still open; the expression may also be a plain list of note entries, 1:0:1:60:100 1:1:1:62:100 *)
random-stream = "random-stream" , whitespace , identifier , whitespace , expression , eol ;   (* a named random cursor of a clip: docs/language/13-randomness.md *)
embedded-sequence = "sequence" , "{" , eol , { sequence-line } , "}" , eol ;
sequence-line = { any-char-except-eol } , eol ;
source-body = "source" , "{" , eol , { sequence-line } , "}" , eol ;   (* a tracker block: the text of a module, docs/language/21-tracker-text.md; the brace that closes it stands under "source" *)
drum-pattern = "pattern" , "{" , eol , { blank | comment | pattern-line } , "}" , eol ;   (* a drums block, ample 2: DrumPatternBlock *)
pattern-line = pattern-voice , { ";" , pattern-voice } , [ comment ] , eol ;
pattern-voice = identifier , step-group , { ( whitespace | [ whitespace ] , "|" , [ whitespace ] ) , step-group } , { whitespace , voice-option } ;
step-group  = step-char , { step-char } ;   (* x X o f r . the digits < > ? _ % + -: drum-grid steps *)
voice-option = "muted" | ( "level" | "pan" | "swing" | "tune" ) , whitespace , value-text ;
midi-note   = "note" , "{" , eol , { comment | midi-note-field } , "}" , eol ;
midi-note-field = identifier , value-text , eol ;
note-line   = "note" , value-text , eol ;   (* ample 2, one note with named fields: note A2  at 1:0  len 1  vel 100; NoteLines *)
parameter   = identifier , value-text , eol ;
from        = "from" , name , "." , name , "->" , name , [ "disabled" ] , eol ;   (* "disabled" switches the connection off without removing it, see docs/language/04-types-and-ports.md *)

name        = identifier | string ;
identifier  = letter-or-digit-or-dash-or-underscore , { letter-or-digit-or-dash-or-underscore } ;
string      = '"' , { string-char | escape } , '"' ;
escape      = "\" , ( '"' | "\" | "n" | "t" ) ;
number      = digit-run , [ "." , digit-run ] ;
integer     = digit-run ;
value-text  = { any-char-except-eol } ;

(* A module file, modules/NAME.module: the declarations first, then ordinary blocks and nested use statements.
   Inside the module, "from in.<input> -> port" reads a module input; "$name" in a value stands for a parameter. *)
module-file = { blank | comment } , module-decl , { blank | comment | param-decl | input-decl | output-decl | block | use } ;
module-decl = "module" , module-ref , "version" , version , eol ;
param-decl  = "param" , identifier , value-text , eol ;
input-decl  = "input" , identifier , eol ;
output-decl = "output" , identifier , name , "." , name , eol ;

(* A conditional in the code of a helper and in the process of an audio component. The condition is written with the
   parentheses around the whole of it or without: "if (a > 5) {" and "if a > 5 {" are the same conditional, and so are
   "} else if (b) {" and "} else if b {". The parentheses of the whole condition are told from the ones inside it by matching
   them outside strings (so "if (a) && (b) {" is one condition without outer parentheses). The formatter writes the
   parenthesized form; the empty condition "()" and a missing condition are errors. *)
conditional   = if-head , body , { else-if-head , body } , [ else-head , body ] , "}" ;
if-head       = "if" , condition , "{" ;
else-if-head  = "}" , "else" , "if" , condition , "{" ;
else-head     = "}" , "else" , "{" ;
condition     = "(" , expression , ")" | binary ;

(* A record literal: an immutable value with named fields, in the order written; a field is read with a dot (r.steps, r.inner.a). The type is Record. A record is never a recipe input: an operator cannot take one. *)
record-literal = "{" , [ record-field , { "," , record-field } , [ "," ] ] , "}" ;
record-field   = ( identifier | string ) , ":" , expression ;

(* Observation statements: they look at a value and never change the music. The call form and the keyword form are the same statement. *)
observe-statement = ( "log" | "debug" | "trace" | "warn" ) , ( "(" , observe-args , ")" | observe-args ) ;
observe-args      = expression , { "," , observe-named } ;
observe-named     = ( "code" | "hint" | "context" ) , "=" , expression ;

(* fail and require decide the outcome (they are not observations): fail stops the evaluation, require stops it when its condition is false. Named argument: hint only. *)
fail-statement    = "fail" , ( "(" , expression , [ "," , "hint" , "=" , expression ] , ")" | expression , [ "," , "hint" , "=" , expression ] ) ;
require-statement = "require" , ( "(" , require-args , ")" | require-args ) ;
require-args      = expression , [ "," , expression ] , [ "," , "hint" , "=" , expression ] ;

(* throw raises an error: a message, an Error(...) or an error that was caught. try handles it; a try has a catch or a finally. A finally block cannot return, emit or throw. *)
throw-statement = "throw" , ( "(" , expression , ")" | expression ) ;
try-statement   = "try" , code-block , { catch-clause } , [ "finally" , code-block ] ;
catch-clause    = "catch" , "(" , [ type-name ] , identifier , ")" , code-block ;

(* An error declaration: a kind of error with typed fields; one parent (Error by default); a field may be marked dynamic. It is made with the message first and the fields as named arguments. *)
error-declaration = "error" , identifier , [ "extends" , identifier ] , "{" , [ error-field , { [ "," ] , error-field } ] , "}" ;
error-field       = [ "dynamic" ] , type-name , identifier ;

(* assert is an observation: it never changes the music. With assertions off nothing of it is evaluated. *)
assert-statement = "assert" , ( "(" , assert-args , ")" | assert-args ) ;
assert-args      = expression , [ "," , expression ] ;

(* Helpers, types and constants, from docs/language/14-helpers-types-and-dynamic.md. They stand at the start of a line, in a song or in a .amplec file; the order in the file never matters.
   A declaration may run over several lines: it goes on while a brace or a parenthesis is open, or while the next line starts with "|>". *)
helper-decl   = [ "dynamic" ] , "helper" , identifier , "(" , [ param , { "," , param } ] , ")" , [ "->" , type-name ] , [ "bake" , "as" , argument ] , code-block , eol ;   (* "bake as" only on a helper without parameters *)
param         = type-name , identifier , [ "=" , argument ] ;
type-decl     = "type" , identifier , "=" , type-name , { ( "|" | "or" ) , type-name } , eol ;   (* a closed union, file-local *)
const-decl    = "let" , [ type-name ] , identifier , "=" , expression , eol ;   (* a file-wide constant *)
type-name     = identifier , [ "<" , type-arg , ">" ] ;   (* Notes, Int, List<Int>, Range<Note>; a port or property type may also be Control<Hz> or end with ? *)
type-arg      = type-name | unit ;

(* The code of a helper and of a component process: statements in braces, one to a line or separated by ";". Two statements on one line need the ";" (a statement that ends with a block, like if or for, ends there by itself). *)
code-block    = "{" , body , "}" ;
body          = { blank | comment | statement , ( eol | ";" ) } ;
statement     = let-statement | assign-statement | conditional | for-statement | repeat-statement | while-statement | return-statement | emit-statement | try-statement
              | observe-statement | fail-statement | require-statement | throw-statement | assert-statement | expression-statement ;
let-statement = ( ( "let" | "var" ) , [ type-name ] | type-name ) , identifier , "=" , expression ;   (* let is immutable, var is a mutable local; "Notes theme = x" without the word is a let *)
assign-statement = identifier , "=" , expression ;   (* only a var changes *)
for-statement = "for" , identifier , "in" , binary , [ ( ".." | "..=" ) , binary ] , code-block ;   (* a range, or a list or notes to walk over; ".." leaves the end out, "..=" counts it *)
repeat-statement = "repeat" , binary , code-block ;
while-statement = "while" , binary , [ "max" , binary , [ "stop" ] ] , code-block ;   (* the loop is bounded: without max the default limit holds; reaching it is an error unless "stop" is written *)
return-statement = "return" , [ expression ] ;
emit-statement = "emit" , expression , [ "->" , identifier ] ;   (* emit adds notes to the result of a helper that returns Notes; "-> output" names the output in the process of an audio component *)
expression-statement = expression ;

(* Expressions. Lowest binding first: the pipeline, then the conditional, then the binary operators, then the unary ones. *)
expression    = ternary , { "|>" , pipe-stage } ;   (* x |> f(a) is f(x, a) *)
ternary       = binary , [ "?" , expression , ":" , expression ] ;   (* right associative *)
binary        = or-expr ;
or-expr       = and-expr , { "||" , and-expr } ;
and-expr      = compare-expr , { "&&" , compare-expr } ;
compare-expr  = add-expr , { ( "==" | "!=" | "<" | ">" | "<=" | ">=" | "is" ) , add-expr } ;   (* after "is" comes a type name *)
add-expr      = mul-expr , { ( "+" | "-" ) , mul-expr } ;
mul-expr      = unary , { ( "*" | "/" | "%" ) , unary } ;
unary         = ( "!" | "-" ) , unary | atom ;
atom          = quantity | string | "true" | "false" | list | record-literal | bake-value | editable | reference | call | identifier | "(" , expression , ")" ;
postfix       = { "." , identifier , [ "(" , [ argument , { "," , argument } ] , ")" ] } ;   (* a field, r.inner.a, or a method; it follows a reference, a record, a bool or a parenthesised expression *)
quantity      = [ "+" ] , number , [ unit ] ;   (* 3, 0.5beat, 2bars, -4dB, 500ms, 25%; a signed number after a value is read as an addition or subtraction *)
unit          = letter , { letter } | "%" ;
list          = "[" , [ argument , { "," , argument } , [ "," ] ] , "]" | "[" , identifier , "]" ;   (* [name] is the symbol itself, used where a hyphenated name is ambiguous *)
reference     = ( identifier | string ) , "." , identifier ;   (* block.output, as in theme.notes; "my riff".notes for a name that needs quotes *)
call          = identifier , "(" , [ argument , { "," , argument } ] , ")" ;
argument      = identifier , "=" , argument | range | expression ;   (* interval=+7, a named argument *)
range         = binary , ( ".." | "..=" ) , binary ;   (* ".." is half-open, "..=" includes the end *)
pipe-stage    = call | bake-stage | audio-stage ;
bake-stage    = "bake" , name , [ "{" , { any-char } , "}" ] ;   (* the note bake stage, see docs/language/12-note-pipelines.md *)
bake-value    = "bake" , binary , "as" , binary , [ "@" , hash-text ] , [ "override" ] ;   (* a value bake, see docs/language/14-helpers-types-and-dynamic.md section 8 *)
editable      = "editable" , "{" , { any-char } , "}" ;   (* notes the author edits by hand inside a derived value, see docs/language/12-note-pipelines.md *)

(* A component file, docs/language/19-components.md. Its first line states the version; the rest is declarations. A song may hold the same declarations. *)
component-file = { blank | comment } , ample-line , { blank | comment | component | helper-decl | type-decl | const-decl | error-declaration | import-line } ;
ample-line    = "ample" , integer , eol ;   (* required, without it the error is AMP1118; a module file states it the same way *)
import-line   = ( "import" | "reexport" ) , string , [ "as" , identifier ] , eol ;   (* see 19 section 5 *)
component     = { doc-comment | attribute-line } , "component" , component-ref , { "version" , ( version | string ) | "current" | "id" , string } , "{" , eol , { component-line } , "}" , eol ;   (* the header may run over lines; version may also stand in the body *)
doc-comment   = "/**" , { any-char } , "*/" ;   (* see 18 *)
attribute-line = "#[" , attribute , { "," , attribute } , "]" , eol ;   (* only the built-in attributes exist, see 19 section 2 *)
attribute     = identifier , [ "(" , [ value-text ] , ")" ] ;
component-line = blank | comment | doc-comment | attribute-line | "id" , string , eol | "version" , ( version | string ) , eol | "current" , eol | "requires" , identifier , { [ "," ] , identifier } , eol
              | port-decl | property-decl | process-decl | ui-decl | deprecated-decl | migrate-decl | seal-decl ;
port-decl     = ( "input" | "output" ) , identifier , ":" , type-name , [ "?" ] , [ "{" , eol , { blank | comment | port-option } , "}" ] , eol ;   (* in this version a port is Notes, Audio or Control *)
port-option   = ( "optional" , [ "true" | "false" ] | "fallback" , identifier ) , eol ;
property-decl = [ "private" ] , [ "dynamic" ] , "property" , identifier , ":" , type-name , [ "=" , value-text ] , [ "{" , "editor" , identifier , "}" ] , eol ;   (* a default is required except for Notes *)
process-decl  = "process" , code-block , eol ;   (* the body of a helper: the inputs and properties are its parameters; emit, return or the last expression give the output *)
ui-decl       = "ui" , "{" , eol , { any-char-except-eol , eol } , "}" , eol ;   (* see 19 section 10 *)
deprecated-decl = "deprecated" , "{" , eol , { ( "message" , string | "replacement" , name ) , eol } , "}" , eol ;
migrate-decl  = "migrate" , ( [ version , "->" ] , version | "to" , version ) , "{" , eol , { any-char-except-eol , eol } , "}" , eol ;   (* see 19 section 6 *)
seal-decl     = "seal" , "{" , eol , { any-char-except-eol , eol } , "}" , eol ;   (* written by the engine, never by hand; see 19 section 4 *)

(* The process of an audio component is read by the grammar of a helper body, with two forms of its own: emit may name the output (emit-statement above), and a stage may be a processor or a nested component. *)
audio-stage   = identifier , { "." , identifier } , [ "@" , version ] , "(" , [ argument , { "," , argument } ] , ")" ;   (* a processor, or a nested component like koda.fx.echo@1.0.0(...) *)
```

## Text in expressions

`+` joins a text with a text or a number (`"Bar " + 4`), `String(value)` turns a single value into text and `sprintf("Bar %03d", 4)` formats one; they are ordinary expressions and calls, so the grammar has no rule of its own for them. The rules are in doc 14, "Text: joining with +, String(value) and sprintf".

## Statements
| Statement | Shape | Notes |
| --- | --- | --- |
| composition | `composition "name" { ample 3  tempo 92  master-seed 424242 }` | required exactly once; missing is `AMP1001`. `ample N` is the AMPLE version the song was written for (see below); the old word `project` is still read, with the error `AMP1117` and a quick fix |
| features | `features { quality off  lyrics on  assist diff }` | modules are on/off, `assist` is `off diff button auto` |
| lint | `lint { L004 error  L005 info }` | only entries that differ from the default; levels `off info warning error` |
| settings | `settings { acestep.synthModel sft  acestep.vocalIsolation ace }` | plugin settings of this song, pairs of `plugin.name` and a value (text with spaces in quotes); part of the plan of the blocks of that plugin, so changing one makes a new take; at most one line; malformed is `AMP1112`. Project-level settings are only the starting point for new songs |
| layout | `layout "name" 280 20` | node editor position; no meaning for the sound |
| view | `view {` … `}` at the end of the song | what the editors remember besides the sound: `group` (title, members, place), `size`, `pin`, `section "Drop" at 33 for 32` (a named stretch of bars, 1 to 256, no overlap), `line kick "Kick stack"` (a name for the line that holds the block) and `order kick snare` (the order of the lines); since ample 4 also `track 2 "Ideas"` (the name of a free track of the Playlist, 1 to 500), `on 2 bass 5` (the clip of `bass` that starts at bar 5 lies on track 2; without a bar all clips of the block that have no line of their own), `color beat kick lightcoral` (the colour of a voice of a drums block, one of the names of `tint`) and `marker "Drop" at 33` (the name of a bar on the ruler of the Playlist, 1 to 99999). The song does not depend on it: it changes no plan, take or sound. Error AMP1114 for any other line; AMP1121 to AMP1123 for sections. Since spec 1.1 |
| block | `type name [pinned@version] [at ...] [flags] [freeze ...] {` ... `}` | see below |
| comment | `# text` | `# ample-ignore L001` silences rules for the next block |

Finals are project metadata kept in `.ample/finals.json` and managed through the Finals view or API; they are not a statement or block in the AMPLE song language.

## Blocks
```
drums beats at 1 for 8 as intro, 9 for 8 as outro lock {
  kit ample-circuit
  from chords.notes -> trigger
}
```
- **Header order is fixed:** type, name, `pinned@version` (only for a pinned block), placement, flags, freeze. A block that is not pinned follows the definition of its type; whether it is dynamic (`live`) comes from that definition too.
- **Pinned:** `piano keys pinned@2.1 at 1 for 8 {` keeps that version of the block: the same major (the same sound), at least that minor. Block versions are `major.minor` only.
- **Placement:** `at <bar> for <bars> [as <name>]`, several separated by commas. Parts of one block may not overlap (lint L004), except two parts of an `import-audio` with `placements restart`: a crossfade.
- **Flags:** `bake` (the take is stored and used), `lock` (the value is kept), `refresh` (always fetch again), `disabled` (the block produces no take). A connected block that requires a disabled block is implicitly disabled with the warning AMP5253; an unconnected disabled block is simply omitted. `lock` with `refresh` is contradictory (L003).
- **Freeze:** `freeze seeds` or `freeze plan` ([06](06-seeds-and-determinism.md)).
- **Body lines:** a **parameter** is `name value` (the value is the rest of the line, free text, validated by the template); a **from** line is `from <block>.<output> -> <input>`. A parameter name appears once per block.
- The closing `}` of a block over several lines is alone on its line in `ample 1`; from `ample 2` on, text after it on the same line is the next statement.

### A block on one line
A block may stand on one line, in every version: `midi-clip a at 1 for 4 { notes "1:0:1:60:100" }`, `synth x { release 200 ms; attack 5 ms }`, `synth x { }`. It is the same block
as over several lines, with the same sound, takes and messages. This also holds for `use`.

- **Between two settings** stands a `;` or two spaces (or more), as in a section. A section between the braces ends at its own `}`: `synth x { osc 1 { wave saw } release 200 ms }`.
- **In doubt it is an error.** One space before the name of another setting of the block (`synth x { release 200 ms attack 5 ms }`) is `AMP1100`: AMPLE does not guess where a
  setting ends. The fix writes the block over several lines.
- **A body with a text of its own** does not go on one line: `sequence { }`, `source { }`, `pattern { }`, `notes { }` and `scratch { }` (`AMP1100`, with a fix that puts the block over
  several lines when that can be read).
- **No comment between the braces**, as the rest of the line would be the comment. A comment after the closing brace is fine: `synth x { release 200 ms }  # the pad`.
- **Nothing else follows the closing brace** on the line: the next block starts on the next line.

The formatter keeps a block with one setting, or none, on its line and writes one with more over several lines; it never joins lines ([09](09-formatting.md)). An edit in AMPLE
Studio (a knob, the piano roll, a new name) first writes the block it changes over several lines, in the same step of the undo history. The other blocks stay as they are.

### Several statements on a line
A `;` ends a statement: `mix 30 %; size 0.5` is `mix 30 %` and `size 0.5` on two lines. This holds in a block body, a `use` body, a section (`osc 1 { wave saw; level -6 dB }`) and the composition line; a `;` at the end is allowed. A `;` only ends a statement when a space, a tab, `}`, another `;` or the end of the line follows it, and it is outside quotes, outside a `( )`, `[ ]` or `{ }` that opens on the same line, and not in a comment.

From `ample 2` on a `}` ends a statement too: `osc 1 { wave saw }  osc 2 { wave sine }` is two sections, `}  gain -3 dB` closes the section and sets `gain`, and `}  reverb r {` closes a block and opens the next. In `ample 1` the text after the `}` of a section is not read (warning `AMP1140`, with a quick fix that puts it on a line of its own); migrating writes it as a comment, so the song sounds the same.

Where a `;` does not end a statement:

| Where | Why |
| --- | --- |
| `60:100;tie=1`, `;port=5`, `;bend=-300` in notes | a mark of a note: no space after the `;` |
| `map 36=kick;38=snare` | the separator of the map: no space after the `;` |
| in quotes: `text "a; b"` | part of the text |
| note expressions (`notes ... \|>`), helpers, `let`, `type`, components | the note language has its own `;` |
| `notes { }`, `sequence { }`, `source { }`, `scratch { }`, `pattern { }` | read as written by their own readers |
| `features { }`, `settings { }`, `lint { }` and the composition line | inside one `{ }` on the line, where `;` already separates the pairs |
| free text in `ample 1` | `direction`, `music_direction`, `voice`, `text`, `phonemes`, `lexicon`, `spell`, `events`, `fixes`, `settings`, files, sample sets, patterns and voice maps take the rest of their line; in `ample 2` write such text in quotes when it holds a `;` (migrating does it) |

The formatter and the editors write one statement per line.

### Expanded MIDI notes

Only `midi-clip` may use a nested `notes` body. It represents the same notes as the compact `notes` parameter and remains in source after editing:

```ample
midi-clip verse {
  ppq 480
  notes {
    # comment stays with this note
    note {
      bar 18
      start 22
      length 72
      pitch 121
      velocity 96
      channel 5
      bank 0
      program 60
      tie-id 2
    }
  }
}
```

`bar` is one-based. `start` and `length` use quarter-note beats (up to six decimal places) when `ppq` is absent or uses the legacy million-unit scale; otherwise they use integer ticks at the clip's `ppq`. `pitch` is 0–127 and `velocity` is 1–127. `channel`, `bank` and `program` are optional as a complete set; `tie-id` is optional and identifies bar-split segments. The clip remains in 4/4 for note placement; imported meter events stay available in the MIDI event source. `#` comments are retained verbatim and ignored when building note data.

### Notes one to a line (ample 2)

From `ample 2` a `notes` body can also hold one note per line. Each field of a compact entry has a name, so both forms hold the same notes:

```ample
midi-clip bass {
  notes {
    note A2  at 1:0  len 1  vel 100
    note A2  at 1:2  len 1  vel 90  ch 0  bank 0  prog 33  pan=20
  }
}
```

is `notes 1:0:1:45:100 1:2:1:45:90:0:0:33;pan=20`. `note` takes a pitch name (`A2`, `C#4`, `Bb3`; C4 is 60) or a number; `at` is
`bar:beat`, `len` the length in beats and `vel` the velocity, as written in the compact entry. The routing fields `ch`, `bank`, `prog` and
`tie` follow in that order (`tie` only after `prog`, as the ninth field); a mark (`pan=20`, `tie=1000000`, `pitchcurve=auto(...)`) comes last
as `name=value`. Fields may come in any order before the marks. A note line in an `ample 1` song is the error AMP1147.

The editors offer **Expand notes** on a notes line (the `+` in the gutter, or the quick actions: Alt+Enter, Ctrl+.) and **Collapse notes**
inside the block (`-`). Collapsing gives the line back with one space between the notes; quoted notes come back without quotes (the same
value in ample 2). Expanding more than 32 notes asks first (the limit is a setting of the editor). The editors also show a hint after each
note (`A2 · 1 beat · v100`) and fold a notes line to a summary (`4 notes · G2–A2 · bars 1–2`); both are views and leave the text alone.

### Expanded drum pattern

From `ample 2` on, the `pattern` of a `drums` block can be written over several lines. It is the same pattern as the one-line form and builds the same:

```ample
drums beat {
  pattern {
    #      1    2    3    4
    kick   x... .... x... ....  level -2 dB
    snare  ....|x...|....|x...
    hat    x.x.  x.x.  x.x.  x.x.  level -8dB  pan -10
    clap   .... x... | .... x... ; rim ..x. .... ..x. ....  pan 20
  }
}
```

is `pattern kick:x.......x.......@l-2 snare:....x.......x... hat:x.x.x.x.x.x.x.x.@l-8,p-10 clap:....x.......x... rim:..x.......x.....@p20`.

- A line is a voice: its name (no colon), its steps and its options. `;` starts another voice on the same line.
- The steps are the steps of the one-line form (`x X o f r3-10 x7 x?30% < > _` and `.`), in groups. Spaces or one `|` between the groups have
  no meaning; two or more `|` in a row are an error (`AMP1145`, the quick fix writes one).
- The options are words after the steps: `level` (dB, the `l` of the one-line form), `pan` (`p`), `swing` (%, `s`), `tune` (st, `t`) and `muted`
  (`m`). A unit may follow the number with or without a space (`-8 dB`, `-8dB`).
- `#` starts a comment as everywhere; the header over the beats is a comment.
- A line that cannot be read, an empty pattern and a pattern without its `}` are `AMP1146`; in an `ample 1` song `pattern { }` is `AMP1148`.
- A grid that does not fill whole bars gets the same warning as the one-line form (`AMP2095`), on the line of its voice.
- Voice lines of the drum helpers (`hat = every(1/8)`) stay lines of the block, next to `pattern { }`.
- The editors expand the one-line form (a group per beat, the header, the options as words) and collapse it back to the same text. The beat
  separator can be switched between spaces and `|`; the line keeps its length, so the header stays over its beats.

## Error recovery (normative)
A conforming parser **never stops at the first error** and never throws on any input. Required behaviour:
1. A line that is not any statement reports `AMP1100` and parsing continues with the next line.
2. A bad block header reports an error (`AMP1102`-`AMP1106`); the block body is still consumed up to its `}` so later blocks are found. If the header yielded a type and name, the block is kept in the tree (so the editor can still show it); otherwise its body is skipped.
3. A bad body line (`AMP1107`-`AMP1109`) does not remove the block; the rest of the body is parsed.
4. An unclosed block at the end of the file reports `AMP1101` at the block header and keeps the block.
5. Semantic checks (`AMP2xxx`, lint) run on everything that parsed, even when syntax errors exist; blocks that are known to be broken (skipped) take no part in them.
6. The order of diagnostics in the output is by position (line, column, then code) when a tool prints them; implementations may produce them in another order internally, and the corpus compares them **as a set sorted by (line, column, code)**.

The recovery corpus (`../../spec-tests/recovery/`) fixes the expected blocks and codes for broken inputs.

## Modules (use and module files)
`use <module>[@version] as <name> { ... }` puts an instance of a reusable module into the song. The body gives the module's parameters (`name value`) and connects its inputs (`from block.output -> input`, where the last word is the **module's** input name). Other blocks read the instance like a block: `from intro.audio -> audio`, where `audio` is one of the module's outputs. The parser only checks the shape; the module is found and expanded when the song is built (`ample modules expand`, [07](07-references-and-modules.md)).

## AMPLE versions
`ample N` says which version of the language and of the built-in blocks a file was written for. It is a whole number that goes up only when a change could alter how an existing song sounds or reads; it is not the number of the program.

- **In the composition line:** `composition "name" { ample 4  tempo 92  master-seed 424242 }`. The current version is 4; new songs write it. The version is required: a song that says nothing has the error `AMP1118`. Its first quick fix is "Migrate to ample 4 (sound stays)". The second, "Add ample 4 (sound may change)", only writes the current version: a very old .amplet file, written before songs stated a version, was read as `ample 1`, so that fix can change its sound (a measured song went from -9.6 to -1.0 dBFS peak). A song that says `ample 1` gets the warning `AMP1133`, most likely a mistake; an `ample 2` or `ample 3` song is not, and gets only the note `AMP1150` (with the migration) when some of its blocks read differently in ample 4; the song plays as before, and that warning and note never fail `ample check`, also under `strict`. A number this AMPLE does not know (`0`, or higher than it reads) is the error `AMP1119`.
- **In a definition, not in a song:** the definition of a built-in block (and of a component) says since which AMPLE version it reads the same (`"stableSince"` in the template, 1 when it says nothing). A song cannot claim that for its own blocks. When a block was changed after the version a song was written for, that block is shown read-only (with its migrated values) until the song is migrated.
- **Never upgraded by itself:** an older song plays as it always did. The build, Pulse, the live chain and the browser preview carry its blocks to the current version in memory, step by step (`AmpleVersions.ForBuild`); the text on disk only changes when its author migrates it. Every step keeps the sound: where a reading, a default or a name changed, the step writes the old meaning explicitly. A step changes values of parameters or adds parameters; it never moves or removes a line.
- **Migrating:** `ample migrate <file>` shows the steps and the changed lines and writes them with `--write`; the editors offer the same as the quick fix "Migrate to ample 4" (`AMP1118` on a song without a version, `AMP1133` on every ample 1 song, `AMP1150` on an ample 2 or 3 song whose blocks read differently). Migrating writes those blocks in the new form and sets `ample 4`; the song sounds the same before and after, unless the author takes the new sound of a sound choice for a block (from ample 3 to 4, see below).
- **Modules and components:** a module or component file states its own version on a line of its own (`ample 4`), and the line is required: a file without it has the error `AMP1118`, whose first quick fix, for a component file, is "Migrate to ample 4 (sound stays)": it writes what the steps change into the calls of the process and the `ample 4` line, checks that the file builds to the same graph, and never seals again or removes the seal block (`ample migrate <file.amplec>` does the same). Only when that migration is refused (a processor called twice in one statement, a call over several lines, a file that does not build as it stands) is the first fix "Add ample 1 (sound stays)", its reading until 2026-12-14. The second is always "Add ample 4 (sound may change)". Its blocks are read in that version, whatever the version of the song that uses it, and migrating the song leaves the module file as it is. `ample migrate` refuses a module file and writes nothing: its own `ample N` line keeps its sound. New module files are written with `ample 3`.
- **From ample 3 to ample 4:** an `eq`, `bitcrusher`, `filter`, `deesser`, `width` or `duck` (and a `stretch` or `pitch` with an automated value) makes a float take by its type in ample 4; in ample 3 only after a float input (a 16-bit input gives a 16-bit take). `takes ample-legacy-v0.3.0` in such a block keeps the rule of ample 3. A `bass`, `piano` or `guitar` that plays `pack:free/vsco-2-ce/violin-pizzicato` (or a copy of it) plays one octave higher in ample 4, at the pitch its files hold; `tuning ample-legacy-v0.3.0` keeps the names as written. The `variants` block is gone (`AMP2118`). These two steps are **sound choices**: migrating keeps the old sound by default (it writes the legacy word), and the author may take the new sound per block (the migrate dialog lists only the blocks that change, with an A/B; `ample migrate <file> --new-sound` for every block, `--new-sound a,b` for some). The migration deletes a `variants` block and links what read its pick to what fed it. A curve call written with a space before its bracket (`gain auto (1:-3, 5:-6)`, also `lfo`, `env`, `fadein`, `fadeout`) is a curve from ample 4, as `auto(1:-3, 5:-6)`; ample 3 gave no error and played it as no curve. This is a third **sound choice**: migrating keeps the old sound (it writes `curve-calls ample-legacy-v0.3.0` into the block) or, with the new sound, writes the call without the space. The line takes exactly that word; any other word is the error `AMP2119`. A VST3 plugin (`plugin "vst3...."`) is hosted right from ample 4: see the next point.
- **VST3 plugins in ample 4:** up to ample 3 a VST3 plugin that takes notes was a `plugin-effect` and any other a `plugin-instrument`, its sound output was not switched on and its knobs did not all reach it.
  From ample 4 a plugin is what it says it is. An older song keeps the old host. This is a **sound choice** too: migrating writes `vst3-host ample-legacy-v0.3.1` into each such block, or nothing for a
  block that takes the new sound. A block that takes it may need the other block type; the build says so (`AMP5351`). `vst3-host fixed` gives a block of an older song the right host.
- **`loop N` of a pipeline in ample 4:** a `midi-clip` whose notes are a pipeline plays them N times. Up to ample 3 a build played them N times N, as far as the clip was long (`loop 2` played four times).
  An older song keeps that. This is a **sound choice** too: migrating writes `loop-count ample-legacy-v0.3.1` into each such clip, or nothing for a clip that takes the new sound.
- **Bars in a helper in ample 4:** `4bars` that a helper, a constant or a sum gives to the notes of a `midi-clip` (`shift(2 * 4bars)`) is four bars of the song's meter. In ample 3 such a bar had
  four beats in every meter, while `shift(4bars)` written alone in the clip already used the meter. An older song keeps that. This is a **sound choice**: outside 4/4 migrating writes
  `helper-bars ample-legacy-v0.3.2` into each clip whose notes a helper, a constant or a sum works out, or nothing for a clip that takes the new sound.
  The same goes for the steps in a helper (`bars(2..=2)`, `repeat(2)`), for notes written or baked there and for the span of `Note()`.
- **The offset of a sound file in ample 4:** `offset 1 s` in an `import-audio` block waits one second before the sound, for every file. In ample 3 a WAV of 24 bits or more (at 44.1 kHz, without `loop`)
  lost its first second instead, and a block whose first written placement is not its earliest (`at 5 for 2, 1 for 2`) began further on in such a file. An older song keeps that. This is a **sound choice**:
  migrating writes `file-start ample-legacy-v0.3.2` into each block where it can be heard, or nothing for a block that takes the new sound. A block with `placements restart` is right in every version.
- **The end of an echo in ample 4:** a `delay`, `reverb`, `convolution` or `galactic` without a placement rings out after a short sound, until it is 60 dB down and at most 20 seconds. In ample 3 the build
  stopped it at the last bar of the block that feeds it. An older song keeps that. This is a **sound choice**: migrating writes `ring-out ample-legacy-v0.3.2` into each block whose end can be heard, or
  nothing for a block that takes the new sound. A block with `at/for` ends where its placement ends.
- **Readings that are new in ample 4:** each of these is a **sound choice** with a word of its own. The word of the block decides, else the version of the song. An older song keeps its sound and its takes; migrating writes
  `ample-legacy-v0.3.2` into each block where the difference can be heard, or nothing for a block that takes the new sound.
  - `long-time exact` (`delay` with sections): the echo comes at the written `time`. Ample 3 played a time above 486.95 ms at once, without an echo.
  - `open-length content` (`midi-clip`, `drums`, `send`): a block without a placement and without `bars` is as long as what it holds, at least 8 bars: its notes, its `song` line, or the whole song for a send behind a mixer or a
    bus. Ample 3 stopped it after 8 bars; `AMP2293` says so where something is lost.
  - `note-steps exact` (`midi-clip` with a pipeline): `repeat`, `shift` in bars and `bars(a..b)` count the bars of the song, also after a change of the meter, and every pass of `repeat` strikes a tied note again.
  - `long-notes full` (`midi-clip` with a `melody`): a note sounds as long as it says, also over a bar line, at most to the end of the clip. Ample 3 stopped it at the bar line (`AMP2296`).
  - `key-input used` (`gate` and `limiter` without sections): a connected `key` decides, as in a compressor. Ample 3 ignored it.
  - `step-grid beat` (`chop`): every step starts on its own place on the beat. In ample 3 all steps had the length of the first in whole samples, so a long pattern drifted.
  - `width-control follow` (`width` without sections): `width 90 + 70 * k.level` follows its control. Ample 3 played the first number.
  - `bow-loop steady` (`modal`, model `modal`): every note dies out. In ample 3 some pitches with some geometries went on as a tone near 10 kHz.
  - `high-notes held` (`physical`, flute presets `velvet` and `velvet-pure`): held notes above g5 keep their tone.
  - `tone-level headroom` (`sequencer`): the built-in tones are 6 dB softer, so a note at velocity 127 stays below full scale.
  - `last-notes ring` (`master` with its `tail`): an instrument without a placement that plays to the end of the song sounds on with its release. A drum pattern, a sequence, a tracker and a placed block stop at their end.
  - `free-phase song` (`synth` and `sampler` with sections): a free LFO (`retrigger free`), oscillator or operator (`phase-mode free`) runs on the clock of the song, from bar 1, also with later tempos and meters, so a clip that begins in bar 4 meets it a few bars on and a range of the song has the phase of the whole. Ample 3 counted from the first bar of the block, so a clip in bar 4 sounded as one in bar 1.
  - `pulse-offset none` (`synth` with sections): a pulse that is not 50 % wide lies around zero, also while its width moves, so a note begins and ends without a low
    thump. Its peaks are up to 6 dB higher at the same loudness (4 dB at 22 %). In ample 3 the wave had an offset. `sync`, `ring`, `am` and FM read the plain wave in both.
  - `file-read exact` (`import-audio`, `ambience`): a stereo file stays stereo at every sample rate and in every format, in a build and in a preview build, and a file at another rate than the song is
    resampled cleanly. Ample 3 kept stereo only for a file at 44.1 kHz of 16 bits, or (`import-audio`) of 24 bits and more that plays once; the others were mixed to mono. The migration writes the
    word into every such block, for the song does not say what the file is. A 16-bit file at 44.1 kHz builds the same either way.
  - `tied-notes same-pitch` (`midi-clip` and `sequencer`): a piece of a tied note goes on only with a piece of the same tie number, pitch and channel that ends where it starts. In ample 3 the number was enough,
    so where clips that both count their ties from 0 were merged, a `choke` input missed a cut and a plugin missed the `pressure` of a note.
    In a `gm` channel of a sequencer the second of two notes with one tie number was struck again at the bar line.
  - `true-peak-filter long` (`limiter` with `detector { true-peak on }`): the filter that finds the peaks between the samples is twice as long, so bright sound stays under
    the ceiling. Ample 3 could let it pass by up to 1 dB.
  - `voice-peaks keep` (`drum-voice`, and `drums` with synthesized voices): a voice louder than full scale keeps its peaks up to the output of the block; in ample 3 and older
    each voice was cut at full scale first. `voice-peaks ample-legacy-v0.3.2` is the older sound.
  - `gap-notes silent` (every instrument that plays notes, `sequencer`, `midi-clip` and the blocks that change notes): no note begins in a bar between two clips of the block in which it has no clip. In ample 3
    a synth, a sampler, a plugin, a sequencer and most others played it; a piano, a bass, a guitar and a gm did not, but a glide
    (`port`) behind the gap held the note of a piano, bass, gm and `midi-render` through it, so those four have the word too, and a `guitar`, whose last strum rang until the next one,
    also over a gap in the clip that gives its chords.
    A clip or note block with the gap gives no notes there, so whatever reads it is silent.
  - `input-place song` (`send`): a send without a placement plays every sound at its own bar of the song, and whatever is behind it (an echo, a reverb) follows. Ample 3 laid all of
    them on bar 1, so an instrument that begins at bar 5 was heard from bar 1 there. A curve on a level keeps counting from the start of the sound.
    A `crossfade` follows the same rule for its `a` and `b`: without a placement it begins with the earlier of the two and lasts until both end, and `start` counts from there.
    A `vocoder` begins and ends with its `carrier`, and hears its `modulator` at the same bars.
    The same word on a block that listens to a second sound (the `key` of a `compressor`, `gate`, `limiter`, `plugin-effect` and `synth`, the `modulator` of a `talkbox`, the sound
    inputs of a `modal` and a `macro`): that sound is read at the bars of the song where it lies. Ample 3 laid it on the first bar of the block.
  - `clap-render offline` (`plugin-instrument` and `plugin-effect` with a CLAP plugin): a build tells the plugin that it renders, so it may take the time for a better sound. Ample 3 told it nothing.
  - `sfz-keys control` (`sampler`, `drums`, `bass`, `piano`, `guitar` and `sequencer` with an `.sfz` file): `note_offset` and `octave_offset` in
    the `<control>` of the file move its keys, and hold until a later `<control>` writes another value, as in sfizz. With `sfz-keys linuxsampler` a
    new `<control>` begins without them, as in LinuxSampler. Ample 3 played the keys as they are written.
- **Sections of a module:** the sections of a block in a module (`osc`, `amp`, `filter`) play when the module file says `ample 4`. An older module file plays without them, and `AMP2294` says which are left out.
- **The bend of a note over a bar line in ample 4:** such a note is written as tied pieces with the same `;bend=`. From ample 4 that is one glide over the whole note; in ample 3
  every piece glided from its own pitch, so the pitch jumped back at the bar line. A piece with another bend starts its own glide in both. This is a **sound choice**: migrating
  writes `bends ample-legacy-v0.3.1` into a `midi-clip` or `sequencer` that may hold such a note, or nothing for a block that takes the new sound.
  The same word keeps the old **place** of a bend in a song that is not in 4/4: up to ample 3 the bends of a `midi-clip` counted four quarters in every bar, so in 3/4 a bend came before
  its note and was too short. From ample 4 it starts and ends with its note in every meter. Outside 4/4 migrating writes the word into every `midi-clip` that may hold a bend.
- **A clip level with decimals in ample 4:** up to ample 3 a `gm` and a `midi-render` skipped a `volume` or `expression` with decimals in a `midi-clip` (`volume -3.5`, also `-3.0`) and played 0 dB;
  other instruments followed it. From ample 4 it counts everywhere. An older song keeps its sound and shows the note `AMP1157`. This is a **sound choice** per clip: migrating keeps the sound and writes
  `volume 0`, the level that sounded (or `level-decimals ample-legacy-v0.3.1` when another block follows the level); with the new sound the number stays and counts, and the question says how many dB
  that is. `level-decimals exact` makes the decimals count in a clip of an older song.
- **A random clip level in ample 4:** `volume random(0.5, -12, 0, seed=7)` or `walk(...)`, also as `expression` or `pan`, moves every instrument from ample 4. Up to ample 3 only a `gm` and a `midi-render` followed
  it. This is a **sound choice** too: migrating writes the `0` that sounded, or `level-curves ample-legacy-v0.3.1` when a `gm` did follow it; with the new sound the curve stays, and the question gives
  its range. A call that is no curve is an error from ample 4, in every controller of the clip, and the migration takes it out.
- **Who plays the controllers of a clip:** `volume`, `expression` and `pan` reach every instrument, but not a `tracker` (`AMP1157`). `modwheel`, `sustain`, `reverb_send`, `chorus_send` and `cc` reach a `gm` and
  a `midi-render`, the sources `cc0` to `cc127` of a `synth` or `sampler` with sections, and a plugin. Another instrument that gets them has the warning `L012`.
- **From ample 2 to ample 3:** a `delay-llama` without `limit` plays `limit clean` in ample 3: a peak that would pass -0.5 dBFS turns the voice down for a moment, so the waveform keeps its shape. In ample 2 (and 1) its peaks pass a soft knee from -1.9 dBFS, which bends them. Migrating writes `limit ample-legacy-v0.2.2` into every delay-llama without `limit`, also one that is off. A `distortion` without `oversample` shapes at four times the rate in ample 3 (`oversample 4x`, 24 samples late, compensated); in ample 2 (and 1) it shaped four points on a line, which folds more of the clipping back as a fizz. Migrating writes `oversample ample-legacy-v0.2.2` into every distortion without a saturation model (the models are not oversampled). A `bass`, `piano` or `guitar` that plays growlybass, black-and-blue-basses or black-and-green-guitars (file names 12 semitones above the pitch they hold) reads the names at that pitch in ample 3 (`tuning exact`); in ample 2 (and 1) as written. A copy of such a pack in a folder of the project is known by its wav files. Migrating writes `tuning ample-legacy-v0.2.2` into such blocks and into blocks that play a project folder. A sequencer channel keeps the old pitch until it says `tuning=exact`. A block with sections reads as ample 2 or later: the steps from ample 2 on reach it, the ample 1 steps do not.
- **From ample 1 to ample 2:** in a drum grid (`pattern`, `patterns` of `drums` and `drum-voice`) a digit right after `x`, `X`, `o` or `f` is the strength of that step in ample 2 (`x7` is one step at level 7). In ample 1 it is a step of its own, as in AMPLE 0.1.32 (`x7` is a hit and then a step at level 7). Migrating writes such a digit as `x` and the digit: `kick:x7..` becomes `kick:xx7..`. The step editors read and write a grid in the version of its song. Voice lines (`kick = euclid(5, 16)`) came after ample 1 and read the same in both versions.
- **Humanize and quantize in other meters:** in ample 2 a moved note stays inside the song's bar (three beats in 3/4); in ample 1 it stays inside four beats, as in 0.1.32. The song's version decides it; migrating writes `meter ample-legacy-v0.1.32` into `midi-humanize` and `quantize` only when the song's bar is not four beats.
- **Choice words:** in ample 2 every block refuses a word that a choice does not take (`AMP2104`, with the nearest word). In ample 1 such a word plays as in 0.1.32 (`direction inn` of a fade is `out`, `shape linear` is `lin`, an unknown `wave` of a synth is `saw`); a word 0.1.32 refused stays an error. Migrating writes the choice it was read as. The rules are in `spec/old-choices.json`.
- **Steps of a bar in other meters:** a `drums` or `guitar` block without `steps` has four steps for every beat in ample 2 (12 in 3/4 and 6/8, as the grid above says). In ample 1 it had 16 in every meter (the template default); migrating writes `steps 16` into such a block of a song whose bar is not four beats, so the song sounds the same.
- **Sampler and piano ties:** a sampler and a piano (built-in or a sample set) join the pieces of a note tied over a bar line in ample 2 (one strike); in ample 1 every piece strikes again, as in 0.1.32; the song's version decides it; migrating writes `ties restrike` only into a sampler or piano without `ties` that a note over a bar line can reach. A synth joins a tied piece that starts within two samples of the note's end in ample 2 (a note that starts off the beat holds), only on the exact sample in ample 1, and so does a tied slide (synth, sample set, gm, midi-render); migrating writes `ties ample-legacy-v0.1.32` into a synth, gm or midi-render that a note tied from after the first beat of its bar can reach (a note from the first beat ends exactly on the bar line), and `ties restrike` into a bass that a tie can reach (a sample-set bass with slides holds a tied note in ample 2). An arpeggiator takes a tied note as one held note in ample 2 (the run goes on over the bar line, every step is struck); in ample 1, and with `ties join`, the steps of a tied piece carry the tie, as in 0.1.32; migrating writes `ties join` into an arpeggiator that a tie can reach. A strum and a humanize leave the piece of a tied note with its note in ample 2 (the note is held); in ample 1, and with `ties restrike`, they move the piece like any other note, as in 0.1.32; migrating writes `ties restrike` into a strum or humanize that a tie can reach.
- **Units:** a number takes the unit of its parameter or none (`-3` and `-3 dB`); a parameter without a unit takes the number alone. In ample 2 another unit is the error `AMP2113` (`pan 60 %`: write `pan 60`); in ample 1 it is the warning `AMP2099` and the unit is ignored. Migrating writes the number that was played (`pan 32`). A value that takes more than one kind of unit (a fade start in bars or seconds, a delay time in ms or a note value) reads a number without a unit in its first unit, with the warning `AMP2116` and a fix that writes it (`start 5 bars`). The import-audio `offset` also takes beats and its `crossfade` beats and bars (`offset 2 beats`, `crossfade 1 bar`).
- **Text after a number:** in ample 2 a number is the whole value (`pan 20 30` is the error `AMP2114`); in ample 1 the rest is ignored (`AMP2115`). Options of sections follow the same unit and text rules. Migrating writes the number that was played.
- **Units in a curve:** a value of `lfo(...)` and `env(...)` takes dB or no unit; another unit (`%`, `Hz`, `ms`, `st`) is the build error `AMP5371`, and `ample check` gives `AMP2292` first. A point of `auto(...)` also takes the unit of its parameter (`mix auto(1:0 %, 5:25 %)`, `cutoff auto(1:400 Hz, 5:2 kHz)`), and the time of an envelope point takes `ms` or `s` (`points 0:0, 1s:0.3`).
- **1.x ranges:** a compressor, chorus, gate or limiter without sections refuses a value outside its 1.x range in ample 2 (build error `AMP5351`; `ample check` gives `AMP2291` first); in ample 1 the value is cut to the nearest limit with the warning `AMP2021`, as in 0.1.32, and migrating writes that limit (`ratio 30` becomes `ratio 20`).
- **Melody lengths:** a fraction after a melody note is a note value in ample 2 (`c4:1/8` is half a beat) and one beat in ample 1, as in 0.1.32; migrating writes `melody-lengths ample-legacy-v0.1.32` into a midi-clip whose melody has a fraction that is not one beat.
- **Melody words:** in a midi-clip `melody`, a lone `|` is a bar line that takes no time from ample 4 (`AMP1159` when it is not on a bar line of the clip); in ample 3 and older it plays a rest of one beat (`AMP1160`, migrating writes `r`). Any other word that is not a note, a rest (`r`), a dynamics marker (`pp p mp mf f ff`, `<`, `>`) or a bar line is the error `AMP1158` from ample 4 and plays a rest of one beat before it (`AMP1160`).
- **Drum self choke:** a voice that names itself in `choke` (`crash:crash`) is cut by its own next hit in ample 2; in ample 1 a kit (a folder, a set, a kit of voices) skipped that name and the sound of 0.1.32 cut it; migrating leaves the self name out of the choke of a kit (`crash:crash,hat` becomes `crash:hat`).
- **Drum kit:** a drums block without `kit` (and without `set`) plays `ample-circuit` in ample 2 (info `AMP1127`) and the sound of 0.1.32 in ample 1; migrating writes `kit ample-legacy-v0.1.32` into such a block.
- **Kit names:** `ample-circuit`, `808` and `909` without a name play `classic` cymbals in ample 1 and `modern` ones in ample 2; migrating writes the name (`kit 808` becomes `kit 808 classic`, also in `fallback` and `map`). From `ample 4` the `909` without a name is `balanced`; migrating a song of ample 2 or 3 writes `kit 909 modern`, also in `fallback`, `map` and the `source` of a `voice`.
- **Files that import another file** keep that file's own number: a component imported with `use` is read as the version its own file states, never as the importing song's.

## Controls
A **control** is a number over time that comes out of a block (`follow`, `curve`, `map`) and steers a parameter that can be automated (`volume` gain, `pan`, filter `cutoff`, the `mix` of the effects, compressor `threshold`, stretch `speed`, pitch `semitones`; the templates mark them with `"automatable": true`).

- **Types.** `control` is the general one: a level from 0 to 1 that is scaled to the range of the parameter. A `curve` block writes that level in whole numbers from 0 to 1000 (`auto(1:0, 5:1000)`); in an expression and in `threshold` it counts from 0 to 1. `control<Hz>`, `control<dB>`, `control<%>`, `control<ms>`, `control<st>`, ... know their unit and only steer a parameter in that unit (`AMP2253`). A control never connects to audio or MIDI.
- **Expression.** A parameter may read controls: `cutoff 600 Hz + 3000 * traffic.level`, in any order (`traffic.level * 3000 + 600`). When the block has a property with the name after the dot, a value that begins with it reads the property. Numbers (with a unit), `+ - *`, brackets and `block.output` (`"my curve".level` for a name that needs quotes). Everything is integer fixed point with three decimals, so a build is the same everywhere; a general control is a fraction (so `3000 * level` is 0 to 3000). Errors: `AMP2251` (not valid), `AMP2252` (not a control).
- **Connection.** `from traffic.level -> cutoff` connects a control to the parameter named like the input. A parameter has one source: an expression and a connection together are `AMP2254`.
- **Build.** The block that reads a control waits for the block that makes it (cycles are `AMP2010`). The control is a take of its own (`CTL1`: 1000 integer values per second from the first bar of its source); before the renderer runs, a parameter that reads a control is turned into the points of an automation curve, so every renderer follows it like `auto(...)`.
- **Components.** A component port may be `Control` or `Control<unit>`, `follow` and `map` are stages of an audio pipeline (`emit audio |> follow(band="low") |> map(unit="Hz", out_high=4000) -> traffic`), `curve` starts a control from nothing (`emit curve(value="auto(1:0, 4:1000)") -> sweep`) and `fire` turns a control into notes that an instrument plays (`emit audio |> follow(band="low") |> fire(note=36) |> piano() -> audio`).

## The process of an audio component

The process of an audio component is read by the same grammar as the body of a helper (`code-block` in the grammar above), with two forms of its own: `emit ... -> output` names the output it gives (needed when there are several), and a stage may be a processor or a nested component like `koda.fx.echo@1.0.0(...)` (`audio-stage`).

Its statements are `let` (an audio value, a value, or a record), `emit`, `if` / `else if` / `else`, `log` / `debug` / `trace` / `warn`, `fail`, `require` and `try` / `catch` / `finally` (only `catch (e)` or `catch (Error e)`; up to `ample 3` a `try` here also catches a `fail` (with the warning `AMP6023`), which a `try` in a Notes helper never does; since `ample 4` a `fail` is caught nowhere); a statement may span lines. Any other statement of a helper (`for`, `while`, an assignment, `throw` ...) is `AMP2231` on its line. The process is built once, when the instance is expanded, so these run over the values of that instance (doc 19).

## repeat in the process of an audio component
`audio |> repeat(times=cars, delay=2bar, length=24bar)` makes the sound again and again and mixes the copies into one sound. `times` is a whole number from 1 to 16 and may be a property (`property cars: Int = 4`), so the component decides how many copies there are; `delay` is the time before the first copy (default none); the copies are spread evenly over what is left of `length` (the first at `delay`, then every `(length - delay) / times`), or at a fixed distance with `every=4bar` instead of `length`. Times are written with a unit (`bar`, `beat`, `s`, `ms`) and may be calculated from properties. Example: `demo-projects/components/components/street-cars.amplec` (cars that pass a street, with the road also as an output of its own to tweak).

## trim
`trim` finds where the sound of a recording is (the stretches above `threshold` that a silence of at least `gap` separates) and cuts the silence around it, keeping `padding`, with a short `fadein` and `fadeout` if you like. Several stretches in one recording: `sections warn` (default) cuts from the start of the first to the end of the last and puts a warning in the report of the block; `all` does the same without the warning; `first` and `last` take that one stretch. In a component: `road |> trim(sections=all) |> repeat(times=cars, length=length)`, so that each car starts at its first sound and a replaced recording still fits.

## if / else and silence in a component

In the process of an audio component a branch can be chosen by a property: `if (tone) { ... } else if (level) { ... } else { ... }`. The parentheses around the condition are optional (see below). The condition is a Bool property, a number (0 is false) or a calculation, and the branch that is taken is known when the graph is built, so the lines of the other branches are not part of it. A `let` in a branch is available after it, so every branch should give the same names. In a calculation a Bool is 1 or 0, and `if(condition, a, b)` picks one of two values.

`silence()` is blank audio as long as the block it is in (`auto`); `silence(10s)` is as long as you say. It stands where a branch has no sound: `let bed = if...` is written as `if (tone) { let bed = sad |> gain(-6dB) } else { let bed = silence() }`.

## The parentheses of an if

The condition of `if` and `else if` is written with the parentheses around the whole of it or without, in a helper (the Notes language) and in the process of an audio component alike:

```
if (value > 5) {  }          # recommended, and what `ample fmt` writes
if value > 5 {  }            # the same
} else if (value == 5) {  }
} else if value == 5 {  }
```

The two forms may be mixed in one chain and nested inside each other, and both mean exactly the same: no song sounds different, and a component built either way is the same component (its semantic hash reads the form without parentheses as the form with them). The parentheses of the whole condition are told from the ones inside it by matching them, outside strings, so `if (a > 5 && (b < 10 || c == 3)) {`, `if a > 5 && (b < 10 || c == 3) {` and `if (a) && (b) {` are each one condition. `ample fmt` and the editor write `if (condition) {`, `} else if (condition) {` and `} else {`, and writing it again changes nothing.

A mistake in the head is one error at its place: a `(` that is never closed (`if (value > 5 {`), a `)` without a `(`, no condition at all (`if {`), empty parentheses (`else if () {`) or a missing `{`. In the process of a component these are `AMP2231`; a condition that is there but cannot be calculated (`if value > {`) is `AMP2232`, as before.

## Take format

`composition "song" { ample 3  takes float  tempo 120  master-seed 7 }`: the optional `takes float` asks for float takes. Without it every take is 16-bit, also
from `ample 2` on. With it the takes of `mixer`, `bus`, `volume` and a `synth` with sections are 32-bit float: no 16-bit step and no clipping between those
blocks, the mixer and bus add in float without the soft knee, and the master rounds the float mix to 16 bits once with TPDF dither. A block that reads 16 bits
reads a float take as the nearest step. Float takes are twice as large on disk. `takes float` needs `ample 2` or later (AMP1143); float is the only take format
(AMP1142).

## Strict

`composition "song" { ample 3  strict on  tempo 120  master-seed 7 }`: the optional `strict on` makes every warning of the song an error; `strict off`
keeps warnings as warnings, also in a project whose settings say `"strict": true`. See [08](08-diagnostics.md#check-directives-and-strict).

## Meter

`composition "waltz" { ample 3  tempo 96  meter 3/4  master-seed 7 }`: the optional `meter` may stand anywhere in the braces (the settings come in any order; `ample fmt` writes ample, takes, tempo, meter, master-seed). Without it a song is in 4/4. The top number is the beats of a bar (1 to 16), the bottom number the note that gets a beat (2, 4, 8 or 16); anything else is AMP1120 and the song stays in 4/4.

What follows from it, for the whole song: a bar lasts `4 x top / bottom` quarter-note beats (3/4 and 6/8: three, 5/4: five, 7/8: three and a half); `at 3 for 2` still counts bars; the beat of a note (`bar:beat:length:pitch:velocity`) runs from 0 up to the beats of the bar; `1bar` in the note language is one such bar; the grid of a `drums` pattern and of a sequencer row is sixteenth notes, so a bar has 12 steps in 3/4 (a pattern of 16 characters is cut after 12 in a 3/4 song, write 12); `chords Am.F` shares a bar between two chords; a note value such as `1/16` stays a fraction of a whole note (four beats) in every meter; the tempo is quarter notes per minute in every meter, so 6/8 at 120 is a bar of three quarter notes (1.5 seconds).

The studio follows the meter: the piano roll (the bar lines, the snap to a bar, the metronome accent), the step grid of the drum and strum editors (12 steps in 3/4), the lengths shown in seconds, and the local preview in the browser all use the beats of the bar. Another meter later in the song is written with its bar (next section); a meter per clip is not built; MIDI import and export use the meter of the file: the module is cut at the bar lines of its first time signature, the converter records it as `meter=N/D` and warns that the song using the module must say the same meter, and the export reads it back so the notes return on the same ticks. A file that changes meter inside gets one meter and a warning.

## Later tempos and meters

From ample 4 on the tempo and the meter may change in the middle of a song. The composition line then has more of them, each with the bar where it begins:

```
composition "x" { ample 4  tempo 125  tempo 140 at 17  tempo 90 at 33 over 4  meter 4/4  meter 7/8 at 9  meter 4/4 at 11  master-seed 1 }
```

- `tempo 140 at 17`: from the start of bar 17. `tempo 140 at 17:3` begins at its third quarter note, and `17:2.5` or `17:7/3` between two of them.
- `tempo 90 at 33 over 4`: from bar 33 the tempo moves to 90 in a straight line of time and is there four bars later.
- `meter 7/8 at 9`: from the start of bar 9. A meter begins at the start of a bar and changes at once.
- The value without `at` holds from bar 1 and is still required for `tempo`. The entries may come in any order.
- One tempo and one meter at one place, and nothing inside a tempo that is on its way: AMP7130. A song below ample 4 gets AMP7132 with the migration as its fix.

A song with many entries has them in a block, one on a line, under the composition line. `ample fmt` keeps the form; both forms in one song is AMP7131.

```
composition "x" { ample 4  tempo 125  master-seed 1 }
timeline {
  tempo 140 at 17
  meter 7/8 at 9   # the short bar
}
```

Bars keep their numbers and get other lengths: `at 17 for 4` still means bar 17 to 20. A drum pattern that is longer than a shorter bar is read again in every bar and
cut at that bar line, with the warning AMP7133. A delay or an LFO in note values takes the new tempo from the change on, and its phase runs on. Recorded sound and
speech keep their own speed. A song without `at` is built exactly as before.

What stands on one tempo, on purpose:

- `tempo song` of a `tracker` and of an `import-amplet` starts at the tempo of the bar where the block begins. Both follow the later tempos; with `placements restart` every placement of a `tracker` follows the tempos at its own place.
- A rhythm that is written in steps (a drum grid, `rate 1/16 step`) divides every bar of its own meter: in a bar of 7/8 there are 14 sixteenths, in a bar of 4/4 there are 16.
- While you listen in the native Studio, instruments, trackers and effects follow the later tempos live, as the build does. An effect that moves or joins bars (`cut`, `trim`, `shift`,
  `reverse`, `stretch`) and a block that reads a control play what was built. In a browser such a song plays what was built, and only effects that ask no tempo (an equalizer,
  a compressor) run live there.

In both editors the lane above the arrangement shows the entries as chips. Drag a chip to another bar, open it to change its line, press Delete to take it away, or click in an empty place
for a new one. The tempo box beside it holds the tempo of the bar where the cursor is.

**Takes in ample 3.** Nothing written is float takes for every block that has a float path (`TakePrecision`: nearly every sound block; note, curve and text blocks and the model blocks stay 16-bit). `takes 16` keeps 16-bit takes in any version. `takes float ample-legacy-v0.2.2` keeps the four blocks of ample 2 in an ample 3 song (AMP1155 for any other word). Migration 3 to 4 writes `takes 16` or the legacy word, and `plugins off` where the song writes no plugins, so the song sounds as before.
