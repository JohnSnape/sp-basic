' ON ERROR set inside a SUB with the handler at module level (QB 4.5 style), the handler's
' RESUME NEXT going on inside the SUB
DECLARE SUB LoadScores ()
DECLARE SUB Outer ()
DEFINT A-Z
COMMON SHARED failed

CALL LoadScores
PRINT "LoadScores failed ="; failed
CALL Outer
PRINT "end"
END

FileError:
failed = failed + 1
PRINT "module handler: error"; ERR
RESUME NEXT

SUB LoadScores
    ON ERROR GOTO FileError
    OPEN "NOSCORES.DAT" FOR INPUT AS #1
    PRINT "LoadScores goes on after the error"
    ON ERROR GOTO 0
END SUB

SUB Inner
    PRINT "Inner raises error 5"
    x = ASC("")
    PRINT "Inner goes on after RESUME NEXT"
END SUB

SUB Outer
    ON ERROR GOTO FileError
    CALL Inner
    PRINT "Outer done, failed ="; failed
    ON ERROR GOTO 0
END SUB
