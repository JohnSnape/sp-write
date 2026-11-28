// SP-Write: join links between stories placed in one InDesign document.
//
// SP-Write exports a {link:} to an anchor in ANOTHER manuscript as a hyperlink to a web
// address (the @linkurl setting), because one story file cannot point inside another.
// Each such hyperlink is named "TARGET [manuscript n]", for example
// "HSC 430.010 [Penal Code 12]".
//
// After placing several stories (Penal Code.icml, Health and Safety Code.icml, ...) into
// one document, run this script (Window > Utilities > Scripts, or double-click it in the
// Scripts panel). Every hyperlink whose target anchor is now in the document is
// re-pointed at that text destination; the rest keep their web address.
//
// The placed .icml stories are embedded (unlinked) first, because InDesign locks a
// linked story's hyperlinks. Within a book of separate documents, InDesign links across documents itself only
// through its own dialogs, so run it per document holding the stories that cite each
// other.

function spwLinkAnchors(doc) {
    // InDesign locks a story while it is linked to its .icml file, hyperlinks included,
    // so the placed stories are embedded first (Links panel: Unlink). Re-place and run
    // this again after changing a manuscript.
    var unlinked = 0;
    var placed = doc.links.everyItem().getElements();
    for (var p = 0; p < placed.length; p++)
        if (/\.icml$/i.test(placed[p].name)) { placed[p].unlink(); unlinked++; }

    var links = doc.hyperlinks.everyItem().getElements();
    var joined = 0, kept = 0;
    for (var i = 0; i < links.length; i++) {
        var h = links[i];
        if (!(h.destination instanceof HyperlinkURLDestination)) continue;
        var m = /^(.*) \[[^\]]*\]$/.exec(h.name);
        if (!m) continue;
        var d = doc.hyperlinkTextDestinations.itemByName(m[1]);
        if (!d.isValid) { kept++; continue; }
        h.destination = d;
        joined++;
    }
    // web addresses no hyperlink uses any more
    var urls = doc.hyperlinkURLDestinations.everyItem().getElements(), used = {}, removed = 0;
    for (var j = 0; j < links.length; j++)
        if (links[j].destination instanceof HyperlinkURLDestination) used[links[j].destination.id] = 1;
    for (var k = urls.length - 1; k >= 0; k--)
        if (!used[urls[k].id]) { urls[k].remove(); removed++; }
    return joined + " links joined to anchors in this document, " + kept + " left pointing at web addresses" +
        (unlinked ? " (" + unlinked + " placed .icml stories embedded)" : "");
}

if (typeof SPW_NO_RUN == "undefined") {
    if (app.documents.length == 0) alert("Open the document holding the placed SP-Write stories first.");
    else alert(spwLinkAnchors(app.activeDocument));
}
