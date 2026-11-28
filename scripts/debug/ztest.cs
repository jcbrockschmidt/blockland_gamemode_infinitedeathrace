// TEMPORARY: this file is intentionally an empty placeholder. Do NOT delete it.
// A debug session ran it with exec() once, in a live game. Blockland appears to
// cache this as part of the file set of this add-on. It then tries to load the
// file again on the next full boot, although server.cs never references it.
// After a deletion of the file, the next restart showed "ADD-ON CONTAINS SYNTAX
// ERRORS". The cause was a missing file, not a real syntax error. As a silent
// result, activatePackage() in hooks.cs did not run at all. See the feedback
// memory for details.
