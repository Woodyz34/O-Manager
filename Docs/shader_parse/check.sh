#!/bin/bash
# Reads the 3D world's surface shaders with the same small parser Unity runs over them first (MojoShader). What it gives up
# on ("Parser stack overflow") Unity gives up on too, and everything that wears the shader is then drawn flat and unlit.
# Needs cpp, gcc and libmojoshader-dev (apt). Run it before every change of a shader: bash Docs/shader_parse/check.sh
cd "$(dirname "$0")"
[ -x /tmp/shader_parse/mj ] || { mkdir -p /tmp/shader_parse && gcc mj.c -o /tmp/shader_parse/mj -lmojoshader || exit 1; }
D=../../Assets/Resources/Shaders
python3 run.py $D $(cd $D && grep -l "#pragma surface" *.shader)
