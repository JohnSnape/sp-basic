' SP Basic extension (QB 7.1 style): an ON ERROR handler label inside the SUB itself.
' QB 4.5 and QB64-PE only allow module-level handlers, so the expected output is hand-written.
DECLARE SUB LocalTrap ()
CALL LocalTrap
PRINT "end"
END

SUB LocalTrap
    ON ERROR GOTO Here
    y = ASC("")
    PRINT "LocalTrap resumed"
    EXIT SUB
Here:
    PRINT "local handler: error"; ERR
    RESUME NEXT
END SUB
