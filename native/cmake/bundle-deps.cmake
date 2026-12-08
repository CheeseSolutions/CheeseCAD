# Copies the shared libraries LIBRARY needs from SEARCH (vcpkg's lib folder) into DESTINATION, each under the name
# the loader asks for (its SONAME or install name) with symlinks followed: plain files, as .NET publishes them.
# Libraries from anywhere else (glibc, libstdc++, GL, X11, macOS frameworks) are left to the system.
#   cmake -DLIBRARY=<file> -DSEARCH=<dir> -DDESTINATION=<dir> -P bundle-deps.cmake
file(GET_RUNTIME_DEPENDENCIES
    LIBRARIES "${LIBRARY}"
    RESOLVED_DEPENDENCIES_VAR resolved
    DIRECTORIES "${SEARCH}")
file(REAL_PATH "${SEARCH}" search)
set(count 0)
foreach(dependency IN LISTS resolved)
    file(REAL_PATH "${dependency}" real)
    cmake_path(IS_PREFIX search "${real}" NORMALIZE inside)
    if(NOT inside)
        continue()
    endif()
    get_filename_component(name "${dependency}" NAME)
    file(COPY_FILE "${real}" "${DESTINATION}/${name}" ONLY_IF_DIFFERENT)
    math(EXPR count "${count} + 1")
endforeach()
message(STATUS "bundle-deps: ${count} libraries from ${SEARCH} next to ${LIBRARY}")
