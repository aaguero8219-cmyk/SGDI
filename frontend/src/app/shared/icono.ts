import { ChangeDetectionStrategy, Component, ElementRef, effect, inject, input } from '@angular/core';
import {
  FolderCheck, Signpost, CalendarDays, CopyCheck, Accessibility, Archive, ArrowLeft, ArrowRight, ArrowRightLeft, CalendarClock, CircleX, FileDown, FolderTree, Gavel, Landmark, MailPlus, PackageCheck, Reply, Send, Stamp, Undo2, Bell, BookOpen, Building2, Calendar, ChartColumn, Check, ChevronDown, ChevronLeft, ChevronRight, Circle,
  CircleAlert, CircleCheck, CircleUser, Clock, Copy, Download, Eye, EyeOff, FilePlus2, FileText, Filter, Fingerprint, FolderOpen,
  HardDrive, Hash, Hourglass, House, Inbox, Info, KeyRound, LayoutDashboard, ListChecks, Lock, LockKeyhole, LogIn, LogOut, Mail,
  Menu, Monitor, Moon, Network, PenLine, Plus, RefreshCw, RotateCcw, Save, ScrollText, Search, Settings, ShieldAlert, ShieldCheck,
  ShieldOff, SlidersHorizontal, Smartphone, Sun, Tags, Trash2, TriangleAlert, Unlock, UserCheck, UserPlus, UserX, Users, X,
  ScanLine, MapPin, GitCompare, Pencil, Boxes, ListOrdered, FolderInput, Maximize2, Minimize2, Upload, Workflow, ListTree, ChevronUp, MessageSquareText, Eraser, BadgeCheck, CircleHelp, Compass, Play, Pause, Sparkles, Bot, Captions, SquarePlay, Volume2, Cloud, CloudUpload, Files, Printer, Split, ScanText,
  Bold, Italic, Underline, Strikethrough, List, AlignLeft, AlignCenter, AlignRight, AlignJustify, IndentIncrease, IndentDecrease, Table, Link, Image, Undo, Redo,
  Highlighter, Baseline, SeparatorHorizontal, Superscript, Subscript, Signature, Mails, Type,
  PanelLeftClose, PanelLeftOpen, ShieldHalf, Plug, Truck, BookText, Star, Pin, PinOff, Command, CornerDownLeft,
  Paperclip, BellRing, MessageSquareQuote,
  HeartPulse, GraduationCap, Rocket, WandSparkles, Gauge, Leaf, TrendingUp, Activity, Timer, MailCheck, SquareCheck,
  Folder, Bookmark, Share2,
  DoorOpen, User, Camera, Crop, RotateCw, Mic, Square, Contrast, ALargeSmall,
  createElement, type IconNode,
} from 'lucide';

/**
 * Íconos disponibles. El menú es parametrizable, por eso la lista es explícita (y así el paquete
 * solo incluye estos dibujos). Para ofrecer otro ícono en el menú, agréguelo aquí.
 */
export const ICONOS: Record<string, IconNode> = {
  'heart-pulse': HeartPulse, 'graduation-cap': GraduationCap, 'rocket': Rocket, 'wand-sparkles': WandSparkles, 'gauge': Gauge, 'leaf': Leaf, 'trending-up': TrendingUp, 'activity': Activity, 'timer': Timer, 'mail-check': MailCheck, 'square-check': SquareCheck,
  folder: Folder, bookmark: Bookmark, 'share-2': Share2,
  contrast: Contrast, 'a-large-small': ALargeSmall,
  'door-open': DoorOpen, user: User, camera: Camera, crop: Crop, 'rotate-cw': RotateCw,
  accessibility: Accessibility, archive: Archive, 'arrow-right-left': ArrowRightLeft, 'calendar-clock': CalendarClock, 'circle-x': CircleX,
  'file-down': FileDown, 'folder-tree': FolderTree, gavel: Gavel, landmark: Landmark, 'mail-plus': MailPlus, 'package-check': PackageCheck,
  reply: Reply, send: Send, stamp: Stamp, 'undo-2': Undo2, 'arrow-left': ArrowLeft, 'arrow-right': ArrowRight, bell: Bell, 'book-open': BookOpen, 'building-2': Building2, calendar: Calendar,
  'chart-column': ChartColumn, check: Check, 'chevron-down': ChevronDown, 'chevron-left': ChevronLeft, 'chevron-right': ChevronRight,
  'folder-check': FolderCheck, signpost: Signpost, 'calendar-days': CalendarDays, 'copy-check': CopyCheck, paperclip: Paperclip, 'bell-ring': BellRing, 'message-square-quote': MessageSquareQuote, circle: Circle, 'circle-alert': CircleAlert, 'circle-check': CircleCheck, 'circle-user': CircleUser, clock: Clock, copy: Copy,
  download: Download, eye: Eye, 'eye-off': EyeOff, 'file-plus-2': FilePlus2, 'file-text': FileText, filter: Filter, fingerprint: Fingerprint,
  'folder-open': FolderOpen, 'hard-drive': HardDrive, hash: Hash, hourglass: Hourglass, house: House, inbox: Inbox, info: Info,
  'key-round': KeyRound, 'layout-dashboard': LayoutDashboard, 'list-checks': ListChecks, lock: Lock, 'lock-keyhole': LockKeyhole,
  'log-in': LogIn, 'log-out': LogOut, mail: Mail, menu: Menu, monitor: Monitor, moon: Moon, network: Network, 'pen-line': PenLine,
  plus: Plus, 'refresh-cw': RefreshCw, 'rotate-ccw': RotateCcw, save: Save, 'scroll-text': ScrollText, search: Search, settings: Settings,
  'shield-alert': ShieldAlert, 'shield-check': ShieldCheck, 'shield-off': ShieldOff, 'sliders-horizontal': SlidersHorizontal,
  smartphone: Smartphone, sun: Sun, tags: Tags, 'trash-2': Trash2, 'triangle-alert': TriangleAlert, unlock: Unlock,
  'user-check': UserCheck, 'user-plus': UserPlus, 'user-x': UserX, users: Users, x: X,
  workflow: Workflow, 'list-tree': ListTree, 'chevron-up': ChevronUp, cloud: Cloud, 'cloud-upload': CloudUpload,
  'scan-line': ScanLine, 'map-pin': MapPin, 'git-compare': GitCompare, pencil: Pencil, boxes: Boxes, 'list-ordered': ListOrdered,
  'folder-input': FolderInput, 'maximize-2': Maximize2, 'minimize-2': Minimize2, upload: Upload, 'message-square-text': MessageSquareText, eraser: Eraser, 'badge-check': BadgeCheck, 'circle-help': CircleHelp, compass: Compass,
  play: Play, pause: Pause, mic: Mic, square: Square, sparkles: Sparkles, bot: Bot, captions: Captions, 'square-play': SquarePlay, 'volume-2': Volume2,
  files: Files, printer: Printer, split: Split, 'scan-text': ScanText,
  bold: Bold, italic: Italic, underline: Underline, strikethrough: Strikethrough, list: List, 'align-left': AlignLeft,
  'align-center': AlignCenter, 'align-right': AlignRight, 'align-justify': AlignJustify, 'indent-increase': IndentIncrease, 'indent-decrease': IndentDecrease,
  table: Table, link: Link, image: Image, undo: Undo, redo: Redo, highlighter: Highlighter, baseline: Baseline, 'separator-horizontal': SeparatorHorizontal,
  superscript: Superscript, subscript: Subscript, signature: Signature, mails: Mails, type: Type,
  'panel-left-close': PanelLeftClose, 'panel-left-open': PanelLeftOpen,
  'shield-half': ShieldHalf, plug: Plug, truck: Truck, 'book-text': BookText, star: Star, pin: Pin, 'pin-off': PinOff, command: Command, 'corner-down-left': CornerDownLeft,
};

export const NOMBRES_ICONOS = Object.keys(ICONOS).sort();

@Component({
  selector: 'app-icono',
  template: '',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { 'aria-hidden': 'true', style: 'display:inline-flex;flex:none;line-height:0' },
})
export class Icono {
  readonly nombre = input.required<string>();
  readonly tam = input(18);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  constructor() {
    effect(() => {
      const svg = createElement(ICONOS[this.nombre()] ?? Circle, { width: this.tam(), height: this.tam(), 'stroke-width': 2 });
      svg.setAttribute('focusable', 'false');
      this.host.nativeElement.replaceChildren(svg);
    });
  }
}
