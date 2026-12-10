import type { JSX } from "preact";
import { useState } from "preact/hooks";
import { IconLock } from "./Icons";

interface TraderAvatarProps {
  traderId: string;
  name: string;
  avatarUrl?: string | null;
  color: string;
  size?: number;
  locked?: boolean;
}

function getInitials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return "?";
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  return `${parts[0][0]}${parts[parts.length - 1][0]}`.toUpperCase();
}

export function TraderAvatar({
  name,
  avatarUrl,
  color,
  size = 24,
  locked = false,
}: TraderAvatarProps): JSX.Element {
  const [imgFailed, setImgFailed] = useState(false);

  const avatar =
    avatarUrl && !imgFailed ? (
      <img
        src={avatarUrl}
        alt={name}
        width={size}
        height={size}
        class="nqt-trader-avatar"
        style={{ borderColor: color, width: `${size}px`, height: `${size}px` }}
        loading="lazy"
        onError={() => setImgFailed(true)}
      />
    ) : (
      <span
        class="nqt-trader-avatar-fallback"
        style={{
          borderColor: color,
          color,
          width: `${size}px`,
          height: `${size}px`,
          fontSize: `${Math.max(9, Math.floor(size * 0.4))}px`,
        }}
        aria-hidden="true"
      >
        {getInitials(name)}
      </span>
    );

  if (!locked) {
    return avatar;
  }

  return (
    <span class="nqt-trader-avatar-wrap is-locked">
      {avatar}
      <span class="nqt-trader-lock-badge" aria-hidden="true">
        <IconLock size={Math.max(8, Math.round(size * 0.36))} />
      </span>
    </span>
  );
}
