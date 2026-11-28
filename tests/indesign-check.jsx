// Run by indesign-check.ps1 through InDesign's COM DoScript.
// Places/opens SP-Write exports headlessly and reports what InDesign sees.
// Arguments: icmlPath, idmlPath, pdfOut (optional; "" to skip),
//            joinIcmls (optional: icml paths split by ";" placed into one document,
//            then joined with tools/link-anchors.jsx), linkAnchorsJsx
var icml = arguments[0], idml = arguments[1], pdfOut = arguments[2];
var joinIcmls = arguments.length > 3 ? arguments[3] : "", linkJsx = arguments.length > 4 ? arguments[4] : "";
app.scriptPreferences.userInteractionLevel = UserInteractionLevels.NEVER_INTERACT;
var out = [];
function log(s) { out.push(s); }

function describeStory(st) {
    var paras = st.paragraphs;
    for (var i = 0; i < paras.length; i++) {
        var p = paras[i];
        var t = p.contents.toString().replace(/[\r\n]/g, "").replace(/﻿|\u0004/g, "#").substr(0, 40);
        var extra = "";
        if (p.startParagraph == StartParagraph.NEXT_PAGE) extra += " [next page]";
        if (p.bulletsAndNumberingListType == ListType.NUMBERED_LIST) extra += " [#" + p.numberingResultNumber + "]";
        log("  " + p.appliedParagraphStyle.name + " | " + t + extra);
    }
    var csr = st.textStyleRanges, seen = {};
    for (var j = 0; j < csr.length; j++) {
        var n = csr[j].appliedCharacterStyle.name;
        if (n.indexOf("[") == 0) continue;
        var key = n + ": " + csr[j].contents.toString().substr(0, 20);
        if (!seen[key]) { seen[key] = 1; log("  char " + key); }
    }
    log("  footnotes=" + st.footnotes.length + " tables=" + st.tables.length);
    for (var k = 0; k < st.footnotes.length; k++) log("  footnote: " + st.footnotes[k].contents.toString().replace(/\u0004/g, "#"));
    for (var m = 0; m < st.tables.length; m++) {
        var tb = st.tables[m];
        log("  table rows=" + tb.rows.length + " cols=" + tb.columns.length + " header=" + tb.headerRowCount +
            " cell[0]=" + tb.cells[0].contents + " style=" + tb.cells[0].paragraphs[0].appliedParagraphStyle.name);
    }
}

function describeLinks(doc) {
    log("  hyperlinks=" + doc.hyperlinks.length + " text destinations=" + doc.hyperlinkTextDestinations.length +
        " url destinations=" + doc.hyperlinkURLDestinations.length);
    var hl = doc.hyperlinks.everyItem().getElements();
    for (var i = 0; i < hl.length && i < 12; i++) {
        var h = hl[i], d = h.destination, where;
        if (d instanceof HyperlinkTextDestination)
            where = "anchor " + d.name + " at '" + d.destinationText.paragraphs[0].contents.toString().substr(0, 24) + "'";
        else if (d instanceof HyperlinkURLDestination) where = "url " + d.destinationURL;
        else where = String(d);
        log("  link '" + h.source.sourceText.contents + "' -> " + where);
    }
}

function swatchesAndIndex(doc) {
    var sw = [];
    for (var i = 0; i < doc.swatches.length; i++)
        if (doc.swatches[i].name.indexOf("SP-Write") == 0) sw.push(doc.swatches[i].name);
    log("  swatches: " + sw.join(", "));
    var red = doc.characterStyles.itemByName("red text");
    if (red.isValid) log("  red text fill = " + red.fillColor.name);
    var bold = doc.characterStyles.itemByName("bold");
    if (bold.isValid) log("  bold fontStyle = " + bold.fontStyle);
    if (doc.indexes.length > 0) {
        var tps = doc.indexes[0].allTopics, names = [];
        for (var i2 = 0; i2 < tps.length; i2++) names.push(tps[i2].name + "(" + tps[i2].pageReferences.length + ")");
        log("  index topics: " + names.join(", "));
    } else log("  no index");
}

// ---- 1. ICML placed into a blank document
try {
    var doc = app.documents.add(false);
    var tf = doc.pages[0].textFrames.add({ geometricBounds: [36, 36, 756, 576] });
    tf.place(File(icml));
    var st = tf.parentStory;
    log("ICML blank doc: paragraphs=" + st.paragraphs.length + " overset=" + tf.overflows);
    for (var li = 0; li < doc.links.length; li++)
        log("  link: " + doc.links[li].name + " status=" + doc.links[li].status);
    describeStory(st);
    describeLinks(doc);
    swatchesAndIndex(doc);
    if (doc.paragraphStyles.itemByName("h1").isValid && doc.paragraphStyles.itemByName("code").isValid)
    log("  h1 pointSize=" + doc.paragraphStyles.itemByName("h1").pointSize +
        " code font=" + doc.paragraphStyles.itemByName("code").appliedFont.name);
    doc.close(SaveOptions.NO);
} catch (e) { log("ICML blank ERROR: " + e + " line " + e.line); }

// ---- 2. ICML placed into a 'template' that already has h1
try {
    var doc2 = app.documents.add(false);
    doc2.paragraphStyles.add({ name: "h1", pointSize: 30 });
    var tf2 = doc2.pages[0].textFrames.add({ geometricBounds: [36, 36, 756, 576] });
    tf2.place(File(icml));
    var firstH1 = tf2.parentStory.paragraphs[0];
    log("ICML template doc: first para style=" + firstH1.appliedParagraphStyle.name +
        " pointSize=" + firstH1.pointSize + " (template says 30)");
    doc2.close(SaveOptions.NO);
} catch (e) { log("ICML template ERROR: " + e + " line " + e.line); }

// ---- 3. IDML opened as a document
try {
    var d3 = app.open(File(idml), false);
    var s3 = d3.stories[0];
    log("IDML: pages=" + d3.pages.length + " frames=" + d3.textFrames.length +
        " overset=" + s3.overflows + " paragraphs=" + s3.paragraphs.length);
    log("  spreads=" + d3.spreads.length);
    for (var p3 = 0; p3 < d3.pages.length; p3++) {
        var pg = d3.pages[p3];
        var fr = pg.textFrames;
        log("  page " + (p3 + 1) + " bounds=" + pg.bounds.join(",") + " frames=" + fr.length +
            (fr.length > 0 ? " frame=" + fr[0].geometricBounds.join(",") + " chars=" + fr[0].characters.length : ""));
    }
    for (var f3 = 0; f3 < d3.textFrames.length; f3++) {
        var tfx = d3.textFrames[f3];
        log("  frame " + tfx.id + " on " + (tfx.parentPage ? tfx.parentPage.name : "pasteboard") +
            " spread bounds=" + tfx.geometricBounds.join(","));
    }
    describeStory(s3);
    describeLinks(d3);
    swatchesAndIndex(d3);
    if (pdfOut != "") {
        d3.exportFile(ExportFormat.PDF_TYPE, File(pdfOut), false);
        log("  pdf written");
    }
    d3.close(SaveOptions.NO);
} catch (e) { log("IDML ERROR: " + e + " line " + e.line); }

// ---- 4. several ICMLs placed into one document, then joined with link-anchors.jsx
if (joinIcmls != "") {
    try {
        var d4 = app.documents.add(false);
        var files = joinIcmls.split(";");
        for (var f4 = 0; f4 < files.length; f4++) {
            var pg4 = f4 == 0 ? d4.pages[0] : d4.pages.add();
            var tf4 = pg4.textFrames.add({ geometricBounds: [36, 36, 756, 576] });
            tf4.place(File(files[f4]));
        }
        log("JOINED " + files.length + " stories, before link-anchors:");
        describeLinks(d4);
        var SPW_NO_RUN = true;
        $.evalFile(File(linkJsx));
        log("  link-anchors: " + spwLinkAnchors(d4));
        describeLinks(d4);
        d4.close(SaveOptions.NO);
    } catch (e) { log("JOIN ERROR: " + e + " line " + e.line); }
}

out.join("\n");
