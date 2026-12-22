# Keep serialized models and Kotlin serialization metadata
-keepattributes *Annotation*,InnerClasses
-dontnote kotlinx.serialization.AnnotationsKt
-keepclassmembers class kotlinx.serialization.json.** {
    *** Companion;
}
-keepclasseswithmembers class com.wiking.stickynotespro.model.** {
    *;
}
