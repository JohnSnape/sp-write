# SP-Write stylesheet for California law books.
# A manuscript uses it when its first line is   .STYLESHEET CA.ss
# Same format as the command settings:  command | kind | style name | hotkey | description
# Rename the style names to match your InDesign template; the standard commands
# (.H1, .P, .CODE, .TABLE, bold, italic ...) are always available as well.

## Code
.CODETITLE | para | code title  |  | Name of the code or title, once at the top
.SOURCE    | para | source note |  | Where the text came from

## California structure
.DIV      | para | division    |  | Division heading, such as DIVISION 1: GENERAL PROVISIONS
.PART     | para | part        |  | Part heading, such as PART 1: GENERAL PROVISIONS
.TITLE    | para | title       |  | Title heading, such as TITLE 1: GENERAL PROVISIONS
.CHAP     | para | chapter     |  | Chapter heading, such as CHAPTER 1: GENERAL PROVISIONS
.ART      | para | article     |  | Article heading, such as ARTICLE 1: GENERAL PROVISIONS
.GROUP     | para | group heading |  | Unnumbered heading inside a chapter, such as GENERAL PROVISIONS
.GROUP2    | para | group heading 2 |  | Unnumbered heading under a group heading
.HNOTE     | para | heading note  |  | Line under a heading: act title, citation or source

## Sections
.SEC   | para | section       |  | Start of a section: {secno:§ 1.001.} then the catchline or text
.S1    | para | subsection 1  |  | Outermost subdivision; the label, such as (a), is typed
.S2    | para | subsection 2  |  | Second level, such as (1)
.S3    | para | subsection 3  |  | Third level, such as (A)
.S4    | para | subsection 4  |  | Fourth level and deeper, such as (i)
.HIST  | para | history       |  | Enactment and amendment history
.NOTE  | para | law note      |  | Editor's or compiler's note, cross references
@secno | char | section number |  | {secno:§ 1.001.}
@strike| char | struck text    |  | {strike:deleted words} for amendments
@under | char | added text     |  | {under:new words} for amendments
