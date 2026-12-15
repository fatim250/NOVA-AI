import React from "react";

interface NovaSurfaceProps {
  children: React.ReactNode;
  className?: string;
  elevated?: boolean;
}

export const NovaSurface: React.FC<NovaSurfaceProps> = ({
  children,
  className = "",
  elevated = false,
}) => (
  <div
    className={`rounded-xl border transition-colors duration-200 ${
      elevated
        ? "bg-[#131823]/92 border-white/[0.12] shadow-[0_14px_38px_-14px_rgba(0,0,0,0.75)]"
        : "bg-[#0D1017]/90 border-white/[0.08]"
    } ${className}`}
  >
    {children}
  </div>
);

interface NovaSectionHeaderProps {
  eyebrow?: string;
  title: string;
  subtitle?: string;
  action?: React.ReactNode;
}

export const NovaSectionHeader: React.FC<NovaSectionHeaderProps> = ({
  eyebrow,
  title,
  subtitle,
  action,
}) => (
  <div className="flex flex-wrap items-start justify-between gap-3">
    <div className="min-w-0">
      {eyebrow && (
        <div className="text-[10.5px] font-medium uppercase tracking-[0.14em] text-sky-400/90 mb-1">
          {eyebrow}
        </div>
      )}
      <h2 className="text-sm font-semibold tracking-tight text-slate-100">{title}</h2>
      {subtitle && <p className="text-xs text-slate-400 mt-0.5 leading-relaxed">{subtitle}</p>}
    </div>
    {action && <div className="shrink-0 flex items-center gap-2">{action}</div>}
  </div>
);

interface NovaActionTileProps {
  icon: React.ReactNode;
  label: string;
  description: string;
  shortcut?: string;
  accent?: "cyan" | "violet" | "emerald" | "neutral";
  onClick: () => void;
}

export const NovaActionTile: React.FC<NovaActionTileProps> = ({
  icon,
  label,
  description,
  shortcut,
  accent = "neutral",
  onClick,
}) => {
  const accentStyle =
    accent === "cyan"
      ? "hover:border-sky-400/40 focus-visible:ring-sky-400/50"
      : accent === "violet"
      ? "hover:border-violet-400/40 focus-visible:ring-violet-400/50"
      : accent === "emerald"
      ? "hover:border-emerald-400/40 focus-visible:ring-emerald-400/50"
      : "hover:border-white/20 focus-visible:ring-sky-400/40";

  return (
    <button
      type="button"
      onClick={onClick}
      className={`group text-left rounded-xl bg-[#111520]/85 hover:bg-[#171D2B] border border-white/[0.08] p-3.5 transition-all duration-150 focus:outline-none focus-visible:ring-2 cursor-pointer ${accentStyle}`}
    >
      <div className="flex items-center justify-between gap-2 mb-1.5">
        <span className="inline-flex items-center gap-2 text-xs font-semibold text-slate-100 group-hover:text-white">
          <span className="text-sky-300 group-hover:text-sky-200 transition-colors">{icon}</span>
          <span>{label}</span>
        </span>
        {shortcut && (
          <span className="text-[10px] font-mono tabular-nums text-slate-500 group-hover:text-slate-400 whitespace-nowrap">
            {shortcut}
          </span>
        )}
      </div>
      <p className="text-[11px] text-slate-400 leading-snug line-clamp-2">{description}</p>
    </button>
  );
};

interface NovaEmptyStateProps {
  icon: React.ReactNode;
  title: string;
  description: string;
  actionLabel?: string;
  onAction?: () => void;
}

export const NovaEmptyState: React.FC<NovaEmptyStateProps> = ({
  icon,
  title,
  description,
  actionLabel,
  onAction,
}) => (
  <div className="rounded-xl bg-[#0B0E15]/80 border border-dashed border-white/[0.1] px-4 py-5 text-center space-y-2">
    <div className="inline-flex items-center justify-center w-8 h-8 rounded-lg bg-white/[0.04] text-slate-400 mx-auto">
      {icon}
    </div>
    <div className="text-xs font-medium text-slate-200">{title}</div>
    <p className="text-[11px] text-slate-400 max-w-sm mx-auto leading-relaxed">{description}</p>
    {actionLabel && onAction && (
      <div className="pt-1">
        <button
          type="button"
          onClick={onAction}
          className="px-3 py-1.5 rounded-lg bg-sky-500/18 hover:bg-sky-500/28 border border-sky-400/35 text-[11px] font-medium text-sky-100 transition-colors whitespace-nowrap cursor-pointer"
        >
          {actionLabel}
        </button>
      </div>
    )}
  </div>
);
