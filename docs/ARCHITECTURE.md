# Architecture

The single WinUI 3 execution project, Mirror.Desktop, contains the UI, receiver, media handling and screenshot functions. Tests directly reference that project instead of reimplementing production behavior.

- Receiver: user selects an available private IPv4 interface. Discovery advertises the configurable receiver name on that interface. The receiver rejects addresses outside the selected subnet and requires both signature verification and explicit local user approval before media setup. Only a bounded list of approved public identities is held while the app is running.
- Video: The H.264 input queue holds at most 90 access units and 32 MiB of encoded data, counting codec configuration for each unit. On overflow it drops the backlog and resumes at a keyframe. Decoder buffers and the latest display frame are outside this limit. Windows Media Foundation handles decoding and the UI follows dimensions and orientation changes. No automatic video recording.
- Audio: bounded RTP queue, duplicate/empty packet rejection, dynamically linked LGPL FFmpeg AAC decoder and Windows default sound output. Mute affects the app only. Precise inter-stream synchronization remains an open task.
- Screenshot: only the current displayed frame, without controls and letterboxing, saved to a user-chosen PNG file.
- Native: small RTSP header validation library, AAC bridge, and separately identified GPL compatibility layer with source provenance.

No account, online service, analytics, automatic screenshot capture or upload. Only the local receiver log records bounded protocol milestones, timing and frame counts; media and keys are not logged. The app does not change system security settings.

The current receiver is designed for an explicitly selected trusted LAN, not an untrusted public network. It does not support protected content playback, remote control or Internet exposure. Multi-device real-world qualification and long-duration stability remain open.