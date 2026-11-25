' RANDOM and BINARY files: FIELD, LSET/RSET, GET/PUT records and TYPE variables,
' BINARY GET/PUT of numbers and strings, SEEK, LOC, LOF, EOF, INPUT$, MKI$/CVI and friends,
' NAME, KILL, MKDIR, CHDIR, RMDIR
DEFINT A-Z
TYPE Person
    Nam AS STRING * 10
    Age AS INTEGER
    Salary AS DOUBLE
END TYPE
DIM p AS Person

' ---- RANDOM with FIELD
OPEN "FIELD.DAT" FOR RANDOM AS #1 LEN = 20
FIELD #1, 10 AS n$, 2 AS a$, 8 AS s$
PRINT "after FIELD:"; LEN(n$); LEN(a$); LEN(s$)
FOR i = 1 TO 3
    READ nm$, ag, sal#
    LSET n$ = nm$
    LSET a$ = MKI$(ag)
    LSET s$ = MKD$(sal#)
    PUT #1, i
NEXT
RSET n$ = "Right"
PUT #1
PRINT "LOC after PUT:"; LOC(1); "LOF:"; LOF(1)
GET #1, 2
PRINT "record 2: "; RTRIM$(n$); CVI(a$); CVD(s$)
GET #1
PRINT "record 3: "; RTRIM$(n$); CVI(a$); CVD(s$); "LOC:"; LOC(1)
GET #1, 4
PRINT "record 4: ["; n$; "]"
CLOSE #1
DATA "Ann", 31, 52000.5, "Bob", 45, 61000.25, "Cy", 22, 30500

' ---- RANDOM with a TYPE variable
OPEN "PEOPLE.DAT" FOR RANDOM AS #2 LEN = LEN(p)
PRINT "LEN(p) ="; LEN(p)
p.Nam = "Dee": p.Age = 50: p.Salary = 75000.75: PUT #2, 1, p
p.Nam = "Eve": p.Age = 27: p.Salary = 41000: PUT #2, 2, p
p.Nam = "": p.Age = 0: p.Salary = 0
GET #2, 1, p
PRINT "person 1: "; RTRIM$(p.Nam); p.Age; p.Salary
PRINT "LOF:"; LOF(2)
CLOSE #2

' ---- BINARY
OPEN "BIN.DAT" FOR BINARY AS #3
x = 1000: y& = -70000: z! = 1.5: w# = 2.25
PUT #3, , x
PUT #3, , y&
PUT #3, , z!
PUT #3, , w#
t$ = "hello"
PUT #3, , t$
PRINT "SEEK:"; SEEK(3); "LOF:"; LOF(3)
x = 0: y& = 0: z! = 0: w# = 0
GET #3, 1, x
GET #3, , y&
GET #3, , z!
GET #3, , w#
u$ = SPACE$(5)
GET #3, , u$
PRINT x; y&; z!; w#; u$; " LOC:"; LOC(3)
SEEK #3, 3
GET #3, , y&
PRINT "re-read y&:"; y&
v$ = SPACE$(4)
GET #3, 20, v$
PRINT "past end: EOF ="; EOF(3)
CLOSE #3

' ---- INPUT$ from a sequential file
OPEN "SEQ.TXT" FOR OUTPUT AS #4: PRINT #4, "ABCDEFGH": CLOSE #4
OPEN "SEQ.TXT" FOR INPUT AS #4
PRINT "INPUT$:"; INPUT$(3, #4); "/"; INPUT$(2, #4); " LOF:"; LOF(4)
CLOSE #4

' ---- MKx$ / CVx round trips
PRINT CVI(MKI$(-12345)); CVL(MKL$(123456789)); CVS(MKS$(3.25)); CVD(MKD$(-1.125#))
PRINT LEN(MKI$(1)); LEN(MKL$(1)); LEN(MKS$(1)); LEN(MKD$(1))

' ---- directory commands
MKDIR "SUBDIR"
CHDIR "SUBDIR"
OPEN "INNER.TXT" FOR OUTPUT AS #5: PRINT #5, "inner": CLOSE #5
NAME "INNER.TXT" AS "MOVED.TXT"
OPEN "MOVED.TXT" FOR INPUT AS #5: LINE INPUT #5, l$: CLOSE #5
PRINT "renamed file says "; l$
KILL "MOVED.TXT"
CHDIR ".."
RMDIR "SUBDIR"
KILL "SEQ.TXT"
PRINT "done"
END
