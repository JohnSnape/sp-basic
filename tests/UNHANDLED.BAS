' An untrapped error: the message names the .BAS line, read from the debug symbols
DECLARE SUB OpenIt (f$)
PRINT "start"
OpenIt "NOSUCH.TXT"
PRINT "not reached"

SUB OpenIt (f$)
    PRINT "opening "; f$
    OPEN f$ FOR INPUT AS #1
END SUB
