EXTERN fw_resolve:PROC
PUBLIC fw_lazy

_TEXT SEGMENT

fw_lazy PROC FRAME
    push rcx
    .pushreg rcx
    push rdx
    .pushreg rdx
    push r8
    .pushreg r8
    push r9
    .pushreg r9
    sub rsp, 68h
    .allocstack 68h
    movdqa XMMWORD PTR [rsp+20h], xmm0
    .savexmm128 xmm0, 20h
    movdqa XMMWORD PTR [rsp+30h], xmm1
    .savexmm128 xmm1, 30h
    movdqa XMMWORD PTR [rsp+40h], xmm2
    .savexmm128 xmm2, 40h
    movdqa XMMWORD PTR [rsp+50h], xmm3
    .savexmm128 xmm3, 50h
    .endprolog
    mov ecx, eax
    call fw_resolve
    movdqa xmm0, XMMWORD PTR [rsp+20h]
    movdqa xmm1, XMMWORD PTR [rsp+30h]
    movdqa xmm2, XMMWORD PTR [rsp+40h]
    movdqa xmm3, XMMWORD PTR [rsp+50h]
    add rsp, 68h
    pop r9
    pop r8
    pop rdx
    pop rcx
    jmp rax
fw_lazy ENDP

_TEXT ENDS

END
