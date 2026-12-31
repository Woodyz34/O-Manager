#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <mojoshader/mojoshader.h>
int main(int n,char**a){ FILE*f=fopen(a[1],"rb"); static char b[4000000]; int l=fread(b,1,sizeof b-1,f);
 const MOJOSHADER_astData*d=MOJOSHADER_parseAst(MOJOSHADER_SRC_PROFILE_HLSL_PS_3_0,a[1],b,l,0,0,0,0,0,0,0);
 for(int i=0;i<d->error_count&&i<8;i++) printf("%s:%d: %s\n",d->errors[i].filename?d->errors[i].filename:"",d->errors[i].error_position,d->errors[i].error);
 printf("errors %d\n",d->error_count); return d->error_count>0; }
