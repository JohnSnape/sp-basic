' Number formatting, PRINT USING, string functions and RND, checked against QB64-PE
PRINT 1 / 3
PRINT 1E+20
PRINT -.5
PRINT 2 / 3#
PRINT 1# / 3
PRINT 123456789
PRINT 1234567.8
PRINT 12345678.9#
PRINT .000001
PRINT 1E-07
PRINT -1E+20
x! = 0: PRINT -x!
PRINT 100000 * 3
PRINT 3.14159265358979#
PRINT 1D+300
PRINT 7 \ 2; 7 MOD 3; -7 \ 2; -7 MOD 3
PRINT 2 ^ 10; 2 ^ .5
PRINT CINT(2.5); CINT(3.5); CINT(-2.5)
PRINT INT(-2.5); FIX(-2.5)
PRINT STR$(42); STR$(-1.5)
PRINT VAL("  12.5abc"); VAL("&HFF"); VAL("1E3")
PRINT USING "##.##"; 3.14159
PRINT USING "+###.#"; -2.25
PRINT USING "**$##,###.##"; 1234.5
PRINT USING "##.##^^^^"; 12345.678
PRINT USING "###"; 12345
PRINT USING "& and !"; "Alpha"; "Beta"
PRINT USING "##.##-"; -5
PRINT USING "Item ## costs $$###.##"; 1; 2.5; 2; 10
DIM f AS STRING * 4
PRINT "["; f; "]"; ASC(f)
RANDOMIZE 42
PRINT RND; RND; RND
PRINT LEFT$("hello", 2); RIGHT$("hello", 3); MID$("hello", 2, 3); INSTR("hello", "ll"); LEN("abc")
PRINT UCASE$("aBc"); LCASE$("aBc"); "<"; LTRIM$("  x  "); ">"; CHR$(65); ASC("A")
WRITE 1, "two", 3.5
a% = 32767
PRINT a%; -a% - 1
b& = 100000: PRINT b& * 3; b& \ 7
PRINT 5 > 3; 5 < 3; NOT 0; 6 AND 3; 6 OR 3; 6 XOR 3
END
